#if UNITY_EDITOR
// WorldProbeCatalog.BuildingRoadAudit.Validator.cs
// REPLAYING THE VALIDATOR'S OWN TEST, because "the polygon is not a rect" is not the same as "the polygon test
// should have caught this".
//
// The audit found exactly one building on a carriageway, inside a lot whose polygon is a 12-vertex clipped
// outline rather than a plain rect. That kills the obvious explanation (that the polygon test is arithmetically
// the rect test and so cannot fire) and leaves two candidates that need opposite fixes:
//
//   (i)  THE POLYGON ITSELF IS WRONG - it extends over the fillet, so the guard correctly reports "inside the
//        lot" for a point that is also inside the road. Fix the lot's clipped outline.
//   (ii) THE SAMPLING LET IT THROUGH - the polygon is right, but CityNamedAreaPolygonUtility's rect test only
//        walks the rect's PERIMETER in whole steps from xMin/zMin, so the band within one step of xMax/zMax -
//        which contains the corners - is never sampled. Fix the test.
//
// The way to tell them apart is to run the validator's own algorithm again, here, against the polygon as it is
// recorded NOW, and see what it says. Its parameters are reproduced exactly: the caller passes
// halfExtent = bounds * 0.5 - 0.02 and step = 2f, and the sampled walk floors its step at 0.75 and stops at
// xMax + 0.001 without ever stepping ONTO xMax.
//
// A "FITS" verdict here means the guard ran, saw this building, and said yes - so the polygon is the fault.
// A "DOES NOT FIT" verdict means the guard would reject it today, so either the polygon differed at placement
// time or something returned true without running the test.

using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>Registered, budget-bounded world probes.</summary>
    public static partial class WorldProbeCatalog
    {
        /// <summary>Mirrors the validator's <c>placedBounds * 0.5f - 0.02f</c> half-extent shrink.</summary>
        private const float BuildingRoadValidatorShrink = 0.02f;

        /// <summary>Mirrors the validator's <c>ContainsAxisAlignedRectSampled(..., 2f)</c> sample step.</summary>
        private const float BuildingRoadValidatorStep = 2f;

        private static void AppendValidatorReplay(
            StringBuilder report, List<BuildingFacts> buildings)
        {
            var suspect = 0;
            var suspectOnRoad = 0;
            for (var i = 0; i < buildings.Count; i++)
            {
                if (buildings[i].LotVerdict != 2 || buildings[i].ContainingLotPolygon == null) continue;
                suspect++;
                if (buildings[i].OnRoad) suspectOnRoad++;
            }

            if (suspect == 0)
            {
                report.AppendLine();
                report.AppendLine("[validator replay] nothing to replay: no building sits in a lot whose rect is on a road.");
                return;
            }

            report.AppendLine();
            report.AppendLine("[validator replay - the polygon test re-run against the CURRENT record]");
            report.AppendLine("  in a lot whose RECT is on a road: " + suspect +
                              ",  of which ON the carriageway: " + suspectOnRoad);
            report.AppendLine("  ON-CARRIAGEWAY buildings are listed first: those are the reported defect. The");
            report.AppendLine("  others share the corner lot but do fit inside its clipped polygon.");
            AppendReplayPass(report, buildings, true);
            AppendReplayPass(report, buildings, false);
        }

        private static void AppendReplayPass(StringBuilder report, List<BuildingFacts> buildings, bool onRoad)
        {
            for (var i = 0; i < buildings.Count; i++)
            {
                var building = buildings[i];
                if (building.LotVerdict != 2 || building.ContainingLotPolygon == null) continue;
                if (building.OnRoad != onRoad) continue;

                AppendOneReplay(report, building);
            }
        }

        private static void AppendOneReplay(StringBuilder report, BuildingFacts building)
        {
            var footprint = building.Footprint;
            var halfWidth = Mathf.Max(0.05f, footprint.width * 0.5f - BuildingRoadValidatorShrink);
            var halfDepth = Mathf.Max(0.05f, footprint.height * 0.5f - BuildingRoadValidatorShrink);

            report.AppendLine();
            report.AppendLine("  lot      : " + building.ContainingLotName + "  polygonVerts=" +
                              building.ContainingLotPolygon.Count);
            report.AppendLine("  building : centre " + F2(footprint.center.x) + ", " + F2(footprint.center.y) +
                              "   footprint " + F2(footprint.width) + "x" + F2(footprint.height) +
                              "   ON CARRIAGEWAY=" + (building.OnRoad ? "YES" : "no"));
            report.AppendLine("  scale    : " + F2(building.LocalScale.x) + ", " + F2(building.LocalScale.z) +
                              (Mathf.Abs(building.LocalScale.x - 1f) > 0.001f ||
                               Mathf.Abs(building.LocalScale.z - 1f) > 0.001f
                                  ? "   NON-UNIT -> placed by TryPlaceCandidateFillExact, the path with no"
                                  : "   unit -> placed by TryPlaceCandidate, which does test"));
            if (Mathf.Abs(building.LocalScale.x - 1f) > 0.001f ||
                Mathf.Abs(building.LocalScale.z - 1f) > 0.001f)
            {
                report.AppendLine("              containment test (it scales the instance to its slot rect).");
            }

            var centreInside = ContainsPointExact(building.ContainingLotPolygon, footprint.center);
            report.AppendLine("  centre inside polygon : " + (centreInside ? "yes" : "no"));

            var fits = ReplayRectTest(
                building.ContainingLotPolygon, footprint.center, halfWidth, halfDepth,
                BuildingRoadValidatorStep, out var tested, out var failedAt, out var lastX, out var lastZ);

            report.AppendLine("  perimeter samples     : " + tested + " tested, " +
                              (failedAt >= 0 ? "FIRST FAILURE at index " + failedAt : "none failed"));
            if (failedAt >= 0)
                report.AppendLine("  first failing sample  : " + F2(lastX) + ", " + F2(lastZ));
            report.AppendLine("  nearest polygon edge  : " +
                              F2(DistanceToPolygonEdges(building.ContainingLotPolygon, footprint.center)) +
                              " m from the footprint centre");
            report.AppendLine("  VALIDATOR VERDICT     : " + (fits ? "FITS" : "DOES NOT FIT"));
            report.AppendLine("  " + (fits
                ? "-> the guard ran and said yes, so the POLYGON is the fault: it contains a point that is also"
                : "-> the guard would reject this today: the polygon changed since placement, or the test was"
                ));
            report.AppendLine("  " + (fits
                ? "   inside the carriageway. Fix the lot's clipped outline, not the test."
                : "   never run on this building."));
            report.AppendLine("  polygon vertices (world XZ):");
            for (var v = 0; v < building.ContainingLotPolygon.Count; v++)
            {
                var point = building.ContainingLotPolygon[v];
                report.AppendLine("      [" + v.ToString("D2", CultureInfo.InvariantCulture) + "] " +
                                  F2(point.x).PadLeft(10) + ", " + F2(point.y).PadLeft(10));
            }
        }

        /// <summary>
        ///     Faithful replay of <c>CityNamedAreaPolygonUtility.ContainsAxisAlignedRectSampled</c>. Repeated
        ///     rather than called because that method returns only a bool, and the useful output here is WHICH
        ///     sample failed and how far the walk actually got along each axis.
        /// </summary>
        private static bool ReplayRectTest(
            IReadOnlyList<Vector2> polygon, Vector2 centre, float halfWidth, float halfDepth, float step,
            out int tested, out int failedAt, out float lastX, out float lastZ)
        {
            tested = 0;
            failedAt = -1;
            lastX = 0f;
            lastZ = 0f;

            if (polygon == null || polygon.Count < 3) return false;
            if (!ContainsPointExact(polygon, centre)) return false;

            step = Mathf.Max(0.75f, step);
            var xMin = centre.x - halfWidth;
            var xMax = centre.x + halfWidth;
            var zMin = centre.y - halfDepth;
            var zMax = centre.y + halfDepth;

            for (var x = xMin; x <= xMax + 0.001f; x += step)
            {
                lastX = x;
                if (!ContainsPointExact(polygon, new Vector2(x, zMin)) ||
                    !ContainsPointExact(polygon, new Vector2(x, zMax)))
                {
                    failedAt = tested;
                    return false;
                }

                tested += 2;
            }

            for (var z = zMin; z <= zMax + 0.001f; z += step)
            {
                lastZ = z;
                if (!ContainsPointExact(polygon, new Vector2(xMin, z)) ||
                    !ContainsPointExact(polygon, new Vector2(xMax, z)))
                {
                    failedAt = tested;
                    return false;
                }

                tested += 2;
            }

            return true;
        }

        /// <summary>
        ///     Faithful replay of <c>CityNamedAreaPolygonUtility.ContainsPoint</c>: even-odd ray casting, with
        ///     the same epsilon in the denominator.
        /// </summary>
        private static bool ContainsPointExact(IReadOnlyList<Vector2> polygon, Vector2 point)
        {
            if (polygon == null || polygon.Count < 3) return false;

            var inside = false;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
            {
                var pi = polygon[i];
                var pj = polygon[j];
                var intersects = pi.y > point.y != pj.y > point.y
                                 && point.x < (pj.x - pi.x) * (point.y - pi.y) / ((pj.y - pi.y) + 0.000001f) + pi.x;
                if (intersects) inside = !inside;
            }

            return inside;
        }

        private static float DistanceToPolygonEdges(IReadOnlyList<Vector2> polygon, Vector2 point)
        {
            var best = float.MaxValue;
            for (int i = 0, j = polygon.Count - 1; i < polygon.Count; j = i++)
                best = Mathf.Min(best, DistancePointToSegment(point, polygon[j], polygon[i]));

            return best;
        }
    }
}
#endif
