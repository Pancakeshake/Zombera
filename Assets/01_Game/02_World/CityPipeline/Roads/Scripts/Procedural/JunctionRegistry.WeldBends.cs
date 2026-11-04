using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Weld-bend half of <see cref="JunctionRegistry"/>: the corner where a welded non-carrier
    ///     stops on the carrier's centreline has no city road near it, so the join pass never gives it
    ///     a record and the notch between the two edges stays unpaved. Split out so the join file
    ///     stays under the repository's file-length budget.
    /// </summary>
    public static partial class JunctionRegistry
    {
        /// <summary>
        ///     A welded non-carrier stops on the carrier's bend, so <see cref="AppendJoins" /> never
        ///     gives that corner a record. Build a T at the bend with the non-carrier as an arm and the
        ///     carrier's two directions as unattributed through arms: the existing plan then paves the
        ///     notch, and the carrier is not trimmed because no arm points at either of its ends.
        /// </summary>
        private static void AppendWeldBendJunctions(
            List<JunctionRecord> results,
            List<HighwayCityJoin> joins,
            IReadOnlyList<RoadPolyline> roads)
        {
            for (var j = 0; j < joins.Count; j++)
            {
                var join = joins[j];
                var carrier = roads[join.HighwayRoadIndex];
                if (carrier?.pointsXZ == null || carrier.pointsXZ.Count < 3)
                    continue;

                var bendIndex = join.AtHighwayStart ? 1 : carrier.pointsXZ.Count - 2;
                var bend = carrier.pointsXZ[bendIndex];
                if (IsNearJunction(bend, results, 1.5f))
                    continue;

                if (!TryBuildWeldBend(bend, bendIndex, join, roads, out var record))
                    continue;
                results.Add(record);
            }
        }

        private static bool TryBuildWeldBend(
            Vector2 bend,
            int bendIndex,
            HighwayCityJoin join,
            IReadOnlyList<RoadPolyline> roads,
            out JunctionRecord record)
        {
            record = default;
            var carrier = roads[join.HighwayRoadIndex];
            var points = carrier.pointsXZ;
            var otherArms = new List<JunctionArm>(2);
            var otherDirs = new List<Vector2>(2);
            var otherWidths = new List<float>(2);
            for (var r = 0; r < roads.Count; r++)
            {
                if (r == join.HighwayRoadIndex)
                    continue;
                var other = roads[r];
                if (other?.pointsXZ == null || other.pointsXZ.Count < 2 || other.roadClass != RoadClass.Highway)
                    continue;
                TryAddBendTerminal(otherArms, otherDirs, otherWidths, r, other, bend);
            }

            if (otherArms.Count == 0)
                return false;

            var carrierHalf = Mathf.Max(1f, carrier.widthMeters > 0f ? carrier.widthMeters : 12f) * 0.5f;
            var count = 2 + otherArms.Count;
            var dirs = new Vector2[count];
            var arms = new JunctionArm[count];
            var widths = new float[count];
            var reaches = new float[count];

            // The carrier's own two directions are through arms: deliberately unattributed so
            // SolveOne cannot map either to a polyline end and trim the final piece away.
            dirs[0] = (points[bendIndex - 1] - bend).normalized;
            dirs[1] = (points[bendIndex + 1] - bend).normalized;
            for (var i = 0; i < 2; i++)
            {
                arms[i] = new JunctionArm(-1, false);
                widths[i] = carrierHalf;
                reaches[i] = 0f;
            }

            var maxOtherHalf = carrierHalf;
            for (var i = 0; i < otherArms.Count; i++)
            {
                var index = 2 + i;
                dirs[index] = otherDirs[i];
                arms[index] = otherArms[i];
                widths[index] = otherWidths[i];
                reaches[index] = 0f;
                maxOtherHalf = Mathf.Max(maxOtherHalf, otherWidths[i]);
            }

            // The hull must reach past the notch, not stop at the carriageway half-width: at 6 m it
            // left a 2.4-15.0 m2 wedge on the non-carrier's side. Extend every arm to twice the
            // widest mouth, capped short of the city join so two fills never overlap.
            var finalPiece = Vector2.Distance(join.PositionXZ, bend);
            var reach = Mathf.Max(maxOtherHalf, Mathf.Min(maxOtherHalf * 2f,
                Mathf.Max(0.5f, finalPiece - 2f)));
            for (var i = 0; i < count; i++)
                reaches[i] = reach;

            var kind = count > 3 ? JunctionKind.X : JunctionKind.T;
            record = new JunctionRecord(bend, kind, dirs, carrierHalf * 2f, arms, widths, reaches, true,
                reachAlongOutward: true);
            return true;
        }

        private static void TryAddBendTerminal(
            List<JunctionArm> arms,
            List<Vector2> dirs,
            List<float> widths,
            int roadIndex,
            RoadPolyline other,
            Vector2 bend)
        {
            var points = other.pointsXZ;
            if ((points[0] - bend).sqrMagnitude <= 0.25f)
            {
                arms.Add(new JunctionArm(roadIndex, atEnd: false, terminalJoin: true));
                dirs.Add((points[1] - points[0]).normalized);
                widths.Add(ResolveHalfWidth(other));
                return;
            }

            if ((points[^1] - bend).sqrMagnitude > 0.25f)
                return;
            arms.Add(new JunctionArm(roadIndex, atEnd: true, terminalJoin: true));
            dirs.Add((points[^2] - points[^1]).normalized);
            widths.Add(ResolveHalfWidth(other));
        }

        private static float ResolveHalfWidth(RoadPolyline road) =>
            Mathf.Max(1f, road.widthMeters > 0f ? road.widthMeters : DefaultRoadWidthMeters) * 0.5f;
    }
}
