#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    /// <summary>
    ///     Perimeter fences for the whole-block districts — the .PerimeterFences partial.
    /// </summary>
    /// <remarks>
    ///     Park, Hospital and Military are the districts that are never subdivided into lots.
    ///     They get no <c>DistrictLots</c> container, so the per-lot walk in the .FencesOnly
    ///     partial can never reach them and they end up with no edge at all. Their district
    ///     OUTLINE is the only edge they have, so that is what gets fenced.
    ///     <para>
    ///         The outline is walked as a continuous PATH, not as a set of straight edges. A
    ///         tessellated corner — the bench city's Park 02 is one, eight 4 m sides around a
    ///         rounded corner — is a curve, and fencing each of its sides as its own straight run
    ///         both cuts the corner into chords and gives every side its own run, its own end post,
    ///         and a single module stretched to fill 4 m. Marching the path instead places each
    ///         piece at its true arc position, rotated to the local tangent, so the fence bends
    ///         through the corner the way the shape does.
    ///     </para>
    ///     <para>
    ///         Entrances stay on the STRAIGHT sides only. A side gets one when it is long enough
    ///         to hold whole modules on both sides of the opening; a tessellated curve is made of
    ///         short sides, so none of them qualify and the arc runs unbroken.
    ///     </para>
    /// </remarks>
    internal static partial class CityPrefabResidentialLotBuilder
    {
        /// <summary>
        ///     Scratch for the district outline. <c>GetHubShiftedOutlineXZ</c> hands back ITS OWN
        ///     shared buffer, so it is copied out immediately and never read twice from the marker.
        /// </summary>
        private static readonly List<Vector2> PerimeterOutlineScratch = new();

        private static readonly List<Vector2> PerimeterInsetScratch = new();

        /// <summary>Arc positions of the entrance openings in the current path.</summary>
        private static readonly List<float> PerimeterEntranceArcScratch = new();

        /// <summary>Reused per-edge lengths for the current path.</summary>
        private static readonly List<float> PerimeterEdgeLengthScratch = new();

        /// <summary>Module index ranges covered by the openings, as first/last pairs.</summary>
        private static readonly List<int> PerimeterSkipScratch = new();

        /// <summary>Sample arc positions for the current path — grid steps plus every vertex.</summary>
        private static readonly List<float> PerimeterArcScratch = new();

        /// <summary>
        ///     A vertex turning harder than this is a real CORNER and gets a column, the way a
        ///     rectangular block's corner always has. Below it the path is treated as curving and
        ///     the pieces simply follow it — a tessellated arc turns by only a few degrees per
        ///     vertex, so it is never mistaken for a corner.
        /// </summary>
        private const float CornerAngleDegrees = 30f;

        /// <summary>
        ///     Districts fenced as a block PERIMETER instead of per lot.
        /// </summary>
        /// <remarks>
        ///     Membership is "the lot stage does not subdivide this district", which is exactly
        ///     the condition that makes the lot walk fail. It is deliberately NOT
        ///     <c>SupportsDistrictLots</c>: that predicate answers a different question (can this
        ///     district hold lots at all) and CityCore and Commercial answer true to it while
        ///     still being excluded from fencing on purpose — they are lot fills only.
        /// </remarks>
        private static bool IsPerimeterFencedDistrict(CityDistrictType district) =>
            district is CityDistrictType.Park
                or CityDistrictType.Hospital
                or CityDistrictType.Military;

        /// <summary>
        ///     Fences the outline of a whole-block district, returning 1 if it got a fence.
        /// </summary>
        private static int PlaceDistrictPerimeterFence(
            Transform areaTransform, CityNamedAreaMarker marker, Config config,
            HashSet<string> placedEdges, ref int piecesPlaced,
            StreetPlacementGrid placementGrid = null)
        {
            var streetscape = config.StreetscapeConfig;
            if (streetscape == null || !streetscape.buildDistrictPerimeterFences) return 0;

            // Resolution is per district, so each whole-block district picks its own style rule:
            // the brick-and-railing wall for Park and Hospital, chain-link for Military.
            var choice = ResolveAreaFence(marker, config);
            if (!choice.IsValid) return 0;

            var path = PerimeterInsetScratch;
            BuildPerimeterPath(marker, streetscape.districtPerimeterInsetMeters, path);
            if (path.Count < 4) return 0;

            ClearOldFenceContainer(areaTransform);
            var fenceRoot = CreateFenceContainer(areaTransform);

            // Matches PlaceFencesForLot. FloorVisualHeight is 0 on this path and the hub is
            // flattened, so one plane for the whole perimeter is correct here.
            var groundY = areaTransform.position.y + config.FloorVisualHeight + 0.01f;
            var pieceLength = ResolveFencePieceLength(choice.Prefab);

            var pieces = PlacePathFence(path, streetscape.districtEntranceWidthMeters,
                                        pieceLength, choice, fenceRoot, groundY, placedEdges, placementGrid, config.IntersectsBusReservation);

            piecesPlaced += pieces;
            return pieces > 0 ? 1 : 0;
        }

        /// <summary>
        ///     Builds the closed path to fence: the district's own outline, inset if asked for,
        ///     with the first point repeated at the end so the walk needs no wrap-around.
        /// </summary>
        private static void BuildPerimeterPath(
            CityNamedAreaMarker marker, float insetMeters, List<Vector2> path)
        {
            var outline = PerimeterOutlineScratch;
            outline.Clear();
            outline.AddRange(marker.GetHubShiftedOutlineXZ());

            if (outline.Count < 3)
            {
                // GetHubShiftedOutlineXZ already falls back to the bounds corners, so this is
                // belt-and-braces: a district with no usable shape still gets a fence.
                AppendBoundsRectPath(marker, insetMeters, path);
                return;
            }

            var inset = Mathf.Max(0f, insetMeters);
            var source = outline;
            if (inset > 0.0001f)
            {
                InsetPolygon(outline, inset, PerimeterInsetScratch);
                source = PerimeterInsetScratch;
            }

            ClosePath(source, path);
        }

        /// <summary>Copies a ring, dropping a duplicated last point, then repeats the first.</summary>
        private static void ClosePath(List<Vector2> src, List<Vector2> dst)
        {
            dst.Clear();
            for (var i = 0; i < src.Count; i++)
                dst.Add(src[i]);

            if (dst.Count > 1 && Vector2.Distance(dst[0], dst[dst.Count - 1]) < 0.0001f)
                dst.RemoveAt(dst.Count - 1);

            if (dst.Count > 0)
                dst.Add(dst[0]);
        }

        /// <summary>Fallback shape for a district with no usable outline.</summary>
        private static void AppendBoundsRectPath(
            CityNamedAreaMarker marker, float insetMeters, List<Vector2> path)
        {
            var bounds = marker.GetHubShiftedBoundsXZ();
            var inset = Mathf.Max(0f, insetMeters);
            inset = Mathf.Min(inset, Mathf.Min(bounds.width, bounds.height) * 0.25f);

            var xMin = bounds.xMin + inset;
            var yMin = bounds.yMin + inset;
            var xMax = bounds.xMax - inset;
            var yMax = bounds.yMax - inset;

            path.Clear();
            path.Add(new Vector2(xMin, yMin));
            path.Add(new Vector2(xMax, yMin));
            path.Add(new Vector2(xMax, yMax));
            path.Add(new Vector2(xMin, yMax));
            path.Add(new Vector2(xMin, yMin));
        }

        /// <summary>
        ///     Offsets a polygon inward by <paramref name="inset"/>, mitring each corner so every
        ///     side really does move in by that distance.
        /// </summary>
        /// <remarks>
        ///     Scaling the polygon about its centroid instead would move a long side in further
        ///     than a short one, so the fence would sit at a different distance from the kerb on
        ///     each side of the same block.
        /// </remarks>
        private static void InsetPolygon(List<Vector2> src, float inset, List<Vector2> dst)
        {
            dst.Clear();
            var n = src.Count;
            if (n < 3) return;

            // The signed area gives the winding, which is what makes "inward" unambiguous.
            var area2 = 0f;
            for (var i = 0; i < n; i++)
            {
                var a = src[i];
                var b = src[(i + 1) % n];
                area2 += a.x * b.y - b.x * a.y;
            }
            var sign = area2 >= 0f ? 1f : -1f;

            for (var i = 0; i < n; i++)
            {
                var prev = src[(i + n - 1) % n];
                var cur = src[i];
                var next = src[(i + 1) % n];

                var e0 = cur - prev;
                var e1 = next - cur;
                if (e0.sqrMagnitude < 1e-8f || e1.sqrMagnitude < 1e-8f)
                {
                    dst.Add(cur);
                    continue;
                }
                e0.Normalize();
                e1.Normalize();

                var n0 = new Vector2(-e0.y, e0.x) * sign;
                var n1 = new Vector2(-e1.y, e1.x) * sign;

                var bisector = n0 + n1;
                if (bisector.sqrMagnitude < 1e-8f)
                {
                    // A 180-degree reversal has no bisector; offset along one normal rather than
                    // emitting a NaN vertex.
                    dst.Add(cur + n0 * inset);
                    continue;
                }
                bisector.Normalize();

                // Moving inset/cos(half-angle) along the bisector moves each adjoining side in by
                // exactly `inset`. That term runs to infinity on a needle corner, so it is capped.
                var cosHalf = Vector2.Dot(bisector, n0);
                var miter = cosHalf > 0.25f ? inset / cosHalf : inset * 4f;
                dst.Add(cur + bisector * miter);
            }
        }

        /// <summary>
        ///     Walks the closed path once, placing a module at each arc step rotated to the local
        ///     tangent, leaving the entrance openings clear and putting a column on each side of
        ///     each one.
        /// </summary>
        private static int PlacePathFence(
            List<Vector2> path, float entranceWidth, float pieceLength,
            FenceChoice choice, Transform parent, float groundY, HashSet<string> placedEdges,
            StreetPlacementGrid placementGrid, System.Func<Rect, bool> reserved)
        {
            var lengths = PerimeterEdgeLengthScratch;
            var total = MeasureEdges(path, lengths);
            if (total < 0.5f) return 0;

            var openings = PerimeterEntranceArcScratch;
            CollectEntranceArcPositions(path, lengths, total, entranceWidth, pieceLength, openings);

            // Round, not Ceil: rounding keeps every module within half a module of its true length,
            // where Ceil would compress a path a hair over N modules into N+1.
            var count = Mathf.Max(1, Mathf.RoundToInt(total / pieceLength));
            var spacing = total / count;

            // Sample arc positions: the uniform grid PLUS every path vertex.
            //
            // A vertex is a corner, and the grid knows nothing about it — so a module could
            // straddle one and be drawn as a straight chord ACROSS the corner. That cuts the
            // shape, and it leaves the corner column standing beside a module instead of between
            // two of them, which is the loose column. Adding the vertices as samples makes every
            // corner a module boundary, so the wall turns exactly where the shape turns.
            var arcs = PerimeterArcScratch;
            arcs.Clear();
            arcs.Add(0f);
            for (var i = 1; i <= count; i++) arcs.Add(i * spacing);

            var vertexArc = 0f;
            for (var i = 0; i < lengths.Count - 1; i++)
            {
                vertexArc += lengths[i];
                arcs.Add(vertexArc);
            }
            arcs.Sort();

            var skips = PerimeterSkipScratch;
            skips.Clear();
            CollectOpeningRanges(arcs, openings, entranceWidth, skips);

            var pieces = 0;

            for (var i = 0; i + 1 < arcs.Count; i++)
            {
                if (IsSkippedModule(skips, i)) continue;
                if (!TrySamplePath(path, lengths, arcs[i], out var from, out _)) continue;
                if (!TrySamplePath(path, lengths, arcs[i + 1], out var to, out _)) continue;
                if (FenceOverlapsBusReservation(reserved, from, to)) continue;

                var chord = to - from;
                var chordLength = chord.magnitude;

                // A vertex can land almost on a grid step, and the sliver between the two is
                // narrower than a fence post. Below this the module is dropped rather than
                // squashed into a stub.
                if (chordLength < 0.6f) continue;

                var mid = (from + to) * 0.5f;

                // The grid already knows where the driveways and door paths are, so a module
                // standing on one is dropped rather than built across the opening.
                if (placementGrid != null &&
                    (FenceCutAt(placementGrid, from) || FenceCutAt(placementGrid, mid) ||
                     FenceCutAt(placementGrid, to)))
                    continue;

                placementGrid?.StampFlagsSegment(from, to, 0.1f, StreetGridFlags.Fence);
                pieces += InstantiatePiece(
                    choice.Prefab, new Vector3(mid.x, groundY, mid.y),
                    TangentRotation(chord / chordLength),
                    chordLength / pieceLength, choice, parent);
            }

            // A column on EACH side of every opening, on the sample the wall stops at.
            for (var s = 0; s < skips.Count; s += 2)
            {
                var stopIndex = Mathf.Min(skips[s + 1] + 1, arcs.Count - 1);
                pieces += PlaceOpeningColumn(path, lengths, arcs[skips[s]], groundY, choice, parent, reserved);
                pieces += PlaceOpeningColumn(path, lengths, arcs[stopIndex], groundY, choice, parent, reserved);
            }

            // A column at every genuine corner, the way a rectangular block has always had one.
            pieces += PlaceCornerColumns(path, lengths, groundY, choice, parent, reserved);

            // The de-dupe set is keyed on the shape, so re-running the pass does not stack a
            // second fence on the first. One key for the whole ring is enough here: a district
            // can only be fenced once per pass.
            placedEdges.Add("perimeter:" + Mathf.RoundToInt(path[0].x * 10f) + "," +
                            Mathf.RoundToInt(path[0].y * 10f) + ":" + lengths.Count);
            return pieces;
        }

        private static float MeasureEdges(List<Vector2> path, List<float> lengths)
        {
            lengths.Clear();
            var total = 0f;
            for (var i = 0; i < path.Count - 1; i++)
            {
                var d = Vector2.Distance(path[i], path[i + 1]);
                lengths.Add(d);
                total += d;
            }
            return total;
        }

        /// <summary>
        ///     Arc position of the midpoint of every side long enough to carry an opening.
        /// </summary>
        /// <remarks>
        ///     "Long enough" is the whole straight-side test: an opening needs whole modules on
        ///     BOTH sides of it, and a tessellated curve is made of short sides, so an arc
        ///     naturally qualifies for none and runs unbroken.
        /// </remarks>
        private static void CollectEntranceArcPositions(
            List<Vector2> path, List<float> lengths, float total,
            float entranceWidth, float pieceLength, List<float> openings)
        {
            openings.Clear();
            if (entranceWidth <= 0.01f) return;

            var minSide = entranceWidth + Mathf.Max(1f, pieceLength * 2f) * 2f;
            var travelled = 0f;
            for (var i = 0; i < lengths.Count; i++)
            {
                if (lengths[i] >= minSide) openings.Add(travelled + lengths[i] * 0.5f);
                travelled += lengths[i];
            }
        }

        /// <summary>
        ///     Which modules each opening covers, as first/last index pairs into the sample list.
        /// </summary>
        /// <remarks>
        ///     An opening is measured in metres but a wall is built out of modules, so the modules
        ///     its window touches ARE the gap. Deriving the range from the samples rather than
        ///     from a raw arc window is what makes the flanking columns land where the wall
        ///     actually stops, instead of one buried in the wall and one floating in the gap.
        /// </remarks>
        private static void CollectOpeningRanges(
            List<float> arcs, List<float> openings, float entranceWidth, List<int> skips)
        {
            if (entranceWidth <= 0.01f) return;

            var half = entranceWidth * 0.5f;
            for (var w = 0; w < openings.Count; w++)
            {
                var lo = openings[w] - half;
                var hi = openings[w] + half;
                var first = -1;
                var last = -1;

                for (var i = 0; i + 1 < arcs.Count; i++)
                {
                    if (arcs[i + 1] <= lo || arcs[i] >= hi) continue;
                    if (first < 0) first = i;
                    last = i;
                }

                if (first < 0) continue;
                skips.Add(first);
                skips.Add(last);
            }
        }

        private static bool IsSkippedModule(List<int> skips, int index)
        {
            for (var s = 0; s < skips.Count; s += 2)
                if (index >= skips[s] && index <= skips[s + 1]) return true;
            return false;
        }

        /// <summary>Position and unit tangent at an arc distance along the closed path.</summary>
        private static bool TrySamplePath(
            List<Vector2> path, List<float> lengths, float arc,
            out Vector2 point, out Vector2 tangent)
        {
            point = default;
            tangent = default;
            if (lengths.Count == 0) return false;

            var wrapped = Mathf.Repeat(arc, Mathf.Max(0.0001f, SumOf(lengths)));
            var travelled = 0f;
            for (var i = 0; i < lengths.Count; i++)
            {
                var len = lengths[i];
                if (wrapped <= travelled + len || i == lengths.Count - 1)
                {
                    var t = len > 1e-5f ? Mathf.Clamp01((wrapped - travelled) / len) : 0f;
                    point = Vector2.Lerp(path[i], path[i + 1], t);
                    var d = path[i + 1] - path[i];
                    tangent = d.sqrMagnitude > 1e-10f ? d.normalized : Vector2.right;
                    return true;
                }
                travelled += len;
            }
            return false;
        }

        private static float SumOf(List<float> values)
        {
            var total = 0f;
            for (var i = 0; i < values.Count; i++) total += values[i];
            return total;
        }

        /// <summary>
        ///     Orientation for a piece on a path: the prefab's local +X along the tangent, which
        ///     is the same contract the straight-edge placer uses.
        /// </summary>
        private static Quaternion TangentRotation(Vector2 tangent) =>
            Quaternion.LookRotation(new Vector3(tangent.x, 0f, tangent.y), Vector3.up)
            * Quaternion.Euler(0f, 90f, 0f);

        private static int PlaceOpeningColumn(
            List<Vector2> path, List<float> lengths, float arc, float groundY,
            FenceChoice choice, Transform parent, System.Func<Rect, bool> reserved)
        {
            if (choice.EndPost == null) return 0;
            if (!TrySamplePath(path, lengths, arc, out var point, out var tangent)) return 0;
            if (FenceOverlapsBusReservation(reserved, point, point)) return 0;

            return PlaceRunEndPost(choice, parent, new Vector3(point.x, groundY, point.y),
                                   TangentRotation(tangent));
        }

        /// <summary>
        ///     A column at every vertex that turns sharply enough to be a corner rather than part
        ///     of a curve.
        /// </summary>
        private static int PlaceCornerColumns(
            List<Vector2> path, List<float> lengths, float groundY,
            FenceChoice choice, Transform parent, System.Func<Rect, bool> reserved)
        {
            if (choice.EndPost == null || path.Count < 4) return 0;

            var cosLimit = Mathf.Cos(CornerAngleDegrees * Mathf.Deg2Rad);
            var placed = 0;

            // path is closed (last == first), so vertex i sits between edge i-1 and edge i.
            for (var i = 1; i < path.Count - 1; i++)
            {
                if (FenceOverlapsBusReservation(reserved, path[i], path[i])) continue;
                var incoming = (path[i] - path[i - 1]).normalized;
                var outgoing = (path[i + 1] - path[i]).normalized;
                if (Vector2.Dot(incoming, outgoing) > cosLimit) continue;

                placed += PlaceRunEndPost(
                    choice, parent, new Vector3(path[i].x, groundY, path[i].y),
                    TangentRotation(outgoing));
            }

            return placed;
        }
    }
}
#endif
