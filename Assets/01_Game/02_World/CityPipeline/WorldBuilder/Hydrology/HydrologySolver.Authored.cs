using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>The authored and invented course paths of the non-organic solve.</summary>
    public static partial class HydrologySolver
    {
        private static RiverPolyline[] CombineRivers(RiverPolyline[] first, RiverPolyline[] second)
        {
            var combined = new List<RiverPolyline>(first.Length + second.Length);
            combined.AddRange(first);
            combined.AddRange(second);
            return combined.ToArray();
        }

        private static RiverPolyline[] RouteAuthored(
            LandformField field,
            HydrologyProfile profile,
            WorldMapBoundaryLayout layout,
            bool[] oceanMask,
            bool[] padCore,
            bool[] apron,
            RiverPolyline[] authored,
            int seed,
            List<string> rejectedFeatures,
            RiverRouteShared shared)
        {
            var rivers = new List<RiverPolyline>(authored.Length);
            var count = Mathf.Min(authored.Length, MaxAuthoredCourses);
            for (var i = 0; i < count; i++)
            {
                var source = authored[i];
                if (source?.PointsXZ == null || source.PointsXZ.Length < 2)
                    continue;
                var course = RiverNetworkCourse.MeanderAuthored(
                    new List<Vector2>(source.PointsXZ), field, padCore, profile.SeaLevelWorldY, seed, i * 131 + 7);
                if (TryRouteOne(
                        field, profile, layout, oceanMask, padCore, apron, course.ToArray(),
                        source.StableId, source.RiverSystemStableId, source.Kind,
                        "authored mountain source", shared, null, out var routed, out var error))
                {
                    rivers.Add(routed);
                    continue;
                }

                rejectedFeatures?.Add("authored course " + source.StableId + " omitted (" + error + ")");
            }

            if (authored.Length > count)
            {
                rejectedFeatures?.Add(
                    "only the first " + count + " of " + authored.Length +
                    " authored courses were routed, to bound the solve");
            }

            return rivers.ToArray();
        }

        private static RiverPolyline[] RouteInvented(
            LandformField field,
            HydrologyProfile profile,
            WorldMapBoundaryLayout layout,
            bool[] oceanMask,
            bool[] padCore,
            bool[] apron,
            List<string> rejectedFeatures,
            RiverRouteShared shared)
        {
            if (TryRouteOne(
                    field, profile, layout, oceanMask, padCore, apron, null,
                    InventedRiverStableId, InventedRiverStableId, RiverKind.MainStem,
                    "auto-selected high inland cell", shared, null, out var routed, out var error))
                return new[] { routed };

            // A course that cannot reach the sea is OMITTED, not approximated. Shipping a river that stops in a
            // field is how the diagonal placeholder's dry-land mouth survived as long as it did.
            rejectedFeatures?.Add("no valid ocean route exists; the river was omitted (" + error + ")");
            RiverRouteDiagnosticsCache.Set(new RiverRouteDiagnostics
            {
                routed = false,
                renderedWidthMeters = profile.RiverWidthMeters,
                carveWidthMeters = profile.CarveOpeningWidthMeters,
                omissionReason = error
            });
            return Array.Empty<RiverPolyline>();
        }
    }
}
