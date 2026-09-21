using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Turns authored courses into the <see cref="RiverPolyline" /> records the rest of the pipeline reasons
    /// about, so nothing downstream needs to know whether a course was authored or derived.
    /// </summary>
    public static partial class AuthoredWaterSourceConverter
    {
        /// <summary>
        ///     Stable id for one authored course, derived from the source GUID and spline index.
        /// </summary>
        /// <remarks>
        ///     Those two values are the identity precisely because a designer cannot change them by accident:
        ///     moving a point, reordering controls or resizing a width must not rename the generated root, or the
        ///     reconciler would delete and rebuild the water on a cosmetic edit.
        /// </remarks>
        public static ulong DeriveStableId(string sourceGuid, int splineIndex)
        {
            var hash = new StableHash64();
            hash.Append("zombera.authored-water");
            hash.Append(sourceGuid);
            hash.Append(splineIndex);
            var id = hash.Finalize();
            if (id != 0UL)
                return id;

            // Zero means "no id" throughout this system, so a degenerate hash is folded rather than accepted.
            // BuildRivers rejects a zero anyway, so a doubly-degenerate id fails loudly instead of silently
            // aliasing every other zero-id course.
            var salted = new StableHash64(id);
            salted.Append(sourceGuid);
            salted.Append(splineIndex);
            return salted.Finalize();
        }

        /// <summary>
        ///     Builds one <see cref="RiverPolyline" /> per authored course, reporting anything it had to drop.
        /// </summary>
        /// <remarks>
        ///     Rejected rather than repaired: a course with no GUID has no stable identity, so its generated root
        ///     could not be reconciled, and one with a duplicate id would collide in the footprint plan's
        ///     id-keyed lookup - which throws. Both are authoring mistakes worth naming.
        /// </remarks>
        public static RiverPolyline[] BuildRivers(
            IReadOnlyList<AuthoredWaterCourse> courses,
            LandformField field,
            bool[] oceanMask,
            List<string> rejected)
        {
            if (courses == null || courses.Count == 0)
                return System.Array.Empty<RiverPolyline>();

            var rivers = new List<RiverPolyline>(courses.Count);
            var ids = new HashSet<ulong>();
            for (var i = 0; i < courses.Count; i++)
            {
                // A CLOSED course is a LAKE, not a reach, and is built by BuildLakes. Emitting it here as well
                // would route the lake's shoreline ring as a river CENTRELINE: a ring-shaped trench dug around
                // the basin, with a ribbon tracing the shore instead of covering the open water.
                if (courses[i] != null && courses[i].Closed)
                    continue;

                var river = BuildRiver(courses[i], field, oceanMask, ids, rejected);
                if (river != null)
                    rivers.Add(river);
            }

            return rivers.ToArray();
        }

        private static RiverPolyline BuildRiver(
            AuthoredWaterCourse course,
            LandformField field,
            bool[] oceanMask,
            HashSet<ulong> ids,
            List<string> rejected)
        {
            if (course == null || course.PointCount < 2)
            {
                rejected?.Add("authored course with fewer than two points");
                return null;
            }

            if (string.IsNullOrEmpty(course.SourceGuid))
            {
                rejected?.Add("authored course has no source GUID, so it has no stable identity");
                return null;
            }

            var id = DeriveStableId(course.SourceGuid, course.SplineIndex);
            if (id == 0UL || !ids.Add(id))
            {
                rejected?.Add(
                    "authored course " + course.SourceGuid + "#" + course.SplineIndex +
                    " has a duplicate or degenerate stable id");
                return null;
            }

            var count = course.PointCount;
            var widths = new float[count];
            var depths = new float[count];
            var surfaces = new float[count];
            var waterfalls = new bool[count];
            var hasWaterfall = false;
            for (var p = 0; p < count; p++)
            {
                // A source may author only what it cares about; ValueAt supplies the fallback for the rest.
                widths[p] = Mathf.Max(0f, course.ValueAt(course.WidthMeters, p, 0f));
                depths[p] = Mathf.Max(0f, course.ValueAt(course.DepthMeters, p, 0f));
                // NaN is this system's established "no authored level" sentinel: the reach-order pass already
                // treats it as "derive one instead".
                surfaces[p] = course.ValueAt(course.SurfaceWorldYMeters, p, float.NaN);
                waterfalls[p] = course.IsWaterfallAt(p);
                hasWaterfall |= waterfalls[p];
            }

            var last = course.PointsXZ[count - 1];
            return new RiverPolyline
            {
                StableId = id,
                RiverSystemStableId = id,
                Kind = RiverKind.MainStem,
                // Cloned: authored splines are read-only, and aliasing their array would let a later pass edit
                // the author's data.
                PointsXZ = (Vector2[])course.PointsXZ.Clone(),
                WidthMeters = widths,
                DepthMeters = depths,
                SurfaceWorldYMeters = surfaces,
                // Kept empty when nothing is marked, so "declares no waterfalls" and "declares none here" differ.
                WaterfallAtPoint = hasWaterfall ? waterfalls : System.Array.Empty<bool>(),
                // The same predicate the placeholder course uses, so "ocean mouth" cannot mean two things.
                HasOceanMouth = field != null &&
                                HydrologyPadProtection.PositionBlocked(field, oceanMask, last),
                OceanMouthXZ = last
            };
        }
    }
}
