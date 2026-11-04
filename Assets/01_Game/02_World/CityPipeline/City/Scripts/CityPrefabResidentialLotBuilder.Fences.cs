#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Zombera.World.Roads;

namespace Zombera.World.City
{
    internal static partial class CityPrefabResidentialLotBuilder
    {
        /// <summary>Reused edge buffer — fence placement is single-threaded and non-reentrant.</summary>
        private static readonly List<CityLotFenceEdgeUtility.FenceEdgeSegment> FenceEdgeScratch = new();

        /// <summary>Reused output buffer for the driveway/door-path cuts of one uncovered edge.</summary>
        private static readonly List<CityLotFenceEdgeUtility.FenceEdgeSegment> FenceRunScratch = new();

        /// <summary>Sample step and end trim for a gate cut; one cell is 0.5 m.</summary>
        private const float FenceCutSampleStepMeters = 0.25f;
        private const float FenceCutTrimMeters = 0.3f;
        private const float FenceCutProbeRadiusMeters = 0.15f;

        /// <summary>Piece length per resolved fence prefab (socket span, else renderer-bounds estimate).</summary>
        private static readonly Dictionary<GameObject, float> FencePieceLengthCache = new();

        private static GameObject ResolveResidentialFencePrefab(GameObject fencePrefab)
        {
            var resolvedFence = fencePrefab;
            if (resolvedFence == null)
            {
                resolvedFence = AssetDatabase.LoadAssetAtPath<GameObject>(FencePrefabPath);
                if (resolvedFence == null)
                    Debug.LogWarning("[CityPrefabResidentialLotBuilder] Fence prefab not found.");
            }

            var proxyFence = ResolveProxyFence(resolvedFence);
            return proxyFence != null ? proxyFence : resolvedFence;
        }

        private static int PlaceFencesForLot(
            LotPlacement lot, FenceChoice choice, Transform parent, Rect blockBounds,
            float floorVisualHeight, HashSet<string> placedEdges,
            IReadOnlyList<Vector2> outline, bool fenceAllEdges = false,
            StreetPlacementGrid placementGrid = null)
        {
            var groundY = parent.position.y + floorVisualHeight + 0.01f;

            if ((lot.IsCurvedLot || lot.IsCornerLot) && lot.ClippedOutline != null && lot.ClippedOutline.Count >= 3)
                return PlaceCurvedLotFences(lot.ClippedOutline, outline, choice, parent, groundY, placedEdges,
                    fenceAllEdges, placementGrid);

            return PlaceRectLotFences(lot.Bounds, blockBounds, choice, parent, groundY, placedEdges, fenceAllEdges,
                placementGrid);
        }

        private static int PlaceCurvedLotFences(
            List<Vector2> clip, IReadOnlyList<Vector2> outline,
            FenceChoice choice, Transform parent, float groundY, HashSet<string> placedEdges,
            bool fenceAllEdges, StreetPlacementGrid placementGrid)
        {
            var edges = FenceEdgeScratch;
            edges.Clear();
            CityLotFenceEdgeUtility.AppendCurvedLotFenceEdges(clip, outline, edges, fenceAllEdges);

            var pieces = 0;
            for (var i = 0; i < edges.Count; i++)
                pieces += TryPlaceFenceEdge(edges[i], choice, parent, groundY, placedEdges, placementGrid);

            return pieces;
        }

        private static int PlaceRectLotFences(
            Rect lotRect, Rect blockBounds,
            FenceChoice choice, Transform parent, float groundY, HashSet<string> placedEdges,
            bool fenceAllEdges, StreetPlacementGrid placementGrid)
        {
            var edges = FenceEdgeScratch;
            edges.Clear();
            CityLotFenceEdgeUtility.AppendRectLotFenceEdges(lotRect, blockBounds, edges, fenceAllEdges);

            var pieces = 0;
            for (var i = 0; i < edges.Count; i++)
                pieces += TryPlaceFenceEdge(edges[i], choice, parent, groundY, placedEdges, placementGrid);

            return pieces;
        }

        private static int TryPlaceFenceEdge(
            CityLotFenceEdgeUtility.FenceEdgeSegment edge, FenceChoice choice, Transform parent, float groundY,
            HashSet<string> placedEdges, StreetPlacementGrid placementGrid)
        {
            var ax = edge.X0 < edge.X1 ? edge.X0 : edge.X1;
            var bx = edge.X0 < edge.X1 ? edge.X1 : edge.X0;
            var az = edge.Z0 < edge.Z1 ? edge.Z0 : edge.Z1;
            var bz = edge.Z0 < edge.Z1 ? edge.Z1 : edge.Z0;
            var key = Mathf.RoundToInt(ax * 10f) + "," + Mathf.RoundToInt(az * 10f) + "-"
                    + Mathf.RoundToInt(bx * 10f) + "," + Mathf.RoundToInt(bz * 10f);

            if (!placedEdges.Add(key)) return 0;

            // The key sees only EXACT shared edges. Neighbouring lots can share part of a collinear
            // side/back line (different depths, one shortened by the 3 m corner setback), so place only
            // the part this run's coverage has not fenced yet. Coverage rides on the placed-edge set it
            // belongs to, so no caller signature changes.
            var uncovered = CityFenceLineCoverage.SubtractCovered(placedEdges, edge);
            var pieces = 0;
            for (var i = 0; i < uncovered.Count; i++)
            {
                var runs = CutFenceAtGates(uncovered[i], placementGrid);
                for (var r = 0; r < runs.Count; r++)
                    pieces += PlaceFenceEdge(runs[r], choice, parent, groundY, placementGrid);
            }

            return pieces;
        }

        /// <summary>
        ///     Split one uncovered straight run into the parts that are not over a driveway or a
        ///     door path. The grid already knows both layers, so the fence is simply cut there:
        ///     the 121 edges the replay measured crossing a driveway cannot be produced any more.
        /// </summary>
        /// <remarks>
        ///     The sample index is an integer and the final sample is EXACTLY <c>length</c>. The old
        ///     <c>t += step</c> loop only closed an open run at a sample that happened to equal
        ///     <c>length</c>, so a non-quarter-metre edge (29.20 m, 20.16 m) silently lost its whole
        ///     run: 14,560 edges / 365 km over five seeds (brief 26).
        ///     <para>
        ///         The trim is applied only to a run end that a gate actually blocks. An ungated edge
        ///         returns one run byte-identical to its input, so HEAD's fence for it is unchanged.
        ///     </para>
        /// </remarks>
        private static List<CityLotFenceEdgeUtility.FenceEdgeSegment> CutFenceAtGates(
            CityLotFenceEdgeUtility.FenceEdgeSegment edge, StreetPlacementGrid grid)
        {
            var runs = FenceRunScratch;
            runs.Clear();
            if (grid == null)
            {
                runs.Add(edge);
                return runs;
            }

            var start = edge.Start;
            var end = edge.End;
            var length = Vector2.Distance(start, end);
            if (length < 0.01f)
                return runs;
            var dir = (end - start) / length;

            var steps = Mathf.Max(1, Mathf.CeilToInt(length / FenceCutSampleStepMeters));
            var runStart = -1f;
            var trimRunStart = false;
            var sawGate = false;
            for (var i = 0; i <= steps; i++)
            {
                var at = i == steps ? length : Mathf.Min(i * FenceCutSampleStepMeters, length);
                if (FenceCutAt(grid, start + dir * at))
                {
                    sawGate = true;
                    if (runStart < 0f)
                        continue;
                    EmitGateRun(runs, start, end, dir, length, runStart, at, trimRunStart, true);
                    runStart = -1f;
                    continue;
                }

                if (runStart < 0f)
                {
                    runStart = at;
                    trimRunStart = i > 0;
                }

                if (at < length)
                    continue;
                EmitGateRun(runs, start, end, dir, length, runStart, at, trimRunStart, false);
                runStart = -1f;
            }

            // The final sample is always exactly `length`, so this cannot fire today. It stays as a
            // guard so a future edit cannot reintroduce the silent drop.
            if (runStart >= 0f)
                EmitGateRun(runs, start, end, dir, length, runStart, length, trimRunStart, false);

            // No gate on this edge at all: hand back the original segment untouched, including a
            // sub-0.6 m edge that PlaceFenceEdge still fences (HEAD does). The 0.6 m minimum is a
            // rule for the stubs left BESIDE a gate, not for an ungated edge.
            if (!sawGate)
            {
                runs.Clear();
                runs.Add(edge);
            }

            return runs;
        }

        /// <summary>
        ///     Add one kept run. A gate-blocked boundary is retracted by the trim; the edge's own
        ///     start/end are kept exactly, down to the original <c>Vector2</c> coordinate.
        /// </summary>
        private static void EmitGateRun(
            List<CityLotFenceEdgeUtility.FenceEdgeSegment> runs, Vector2 start, Vector2 end,
            Vector2 dir, float length, float runStart, float runEnd, bool trimStart, bool trimEnd)
        {
            var runBegin = trimStart ? runStart + FenceCutTrimMeters : runStart;
            var runLimit = trimEnd ? runEnd - FenceCutTrimMeters : runEnd;
            if (runLimit - runBegin < 0.6f)
                return;

            var a = runBegin <= 0f ? start : start + dir * runBegin;
            var b = runLimit >= length ? end : start + dir * runLimit;
            runs.Add(new CityLotFenceEdgeUtility.FenceEdgeSegment(a.x, a.y, b.x, b.y));
        }

        private static bool FenceCutAt(StreetPlacementGrid grid, Vector2 point) =>
            grid.AnyCircle(point, FenceCutProbeRadiusMeters, StreetLayer.Driveway,
                StreetGridFlags.DoorPath);

        private static int PlaceFenceEdge(
            CityLotFenceEdgeUtility.FenceEdgeSegment edge, FenceChoice choice, Transform parent, float groundY,
            StreetPlacementGrid placementGrid)
        {
            var fencePrefab = choice.Prefab;
            if (fencePrefab == null) return 0;

            var x0 = edge.X0; var z0 = edge.Z0;
            var x1 = edge.X1; var z1 = edge.Z1;

            // Record the kept run in the layered map, so a later placer sees the fence line even
            // though it is not an occupancy disc.
            placementGrid?.StampFlagsSegment(new Vector2(x0, z0), new Vector2(x1, z1), 0.1f,
                StreetGridFlags.Fence);
            var totalLength = Mathf.Max(0.5f, Vector2.Distance(new Vector2(x0, z0), new Vector2(x1, z1)));
            var dir = new Vector3(x1 - x0, 0f, z1 - z0).normalized;
            var quat = EdgeRotation(x0, z0, x1, z1);

            // Cached per prefab — socket-span lookup and renderer-bounds scan used to
            // re-run for every edge even though the fence prefab never changes mid-pass.
            var pieceLength = ResolveFencePieceLength(fencePrefab);
            var start = new Vector3(x0, groundY, z0);

            // An opening needs whole modules on BOTH sides of it, so a short edge is fenced
            // unbroken rather than squeezed — the same rule the district perimeters use.
            var openingWidth = choice.EdgeOpenings ? Mathf.Max(0f, choice.OpeningWidth) : 0f;
            var minFlank = Mathf.Max(1f, pieceLength * 2f);
            if (openingWidth <= 0.01f || totalLength < openingWidth + minFlank * 2f)
            {
                var whole = PlaceEdgeRun(fencePrefab, pieceLength, totalLength,
                                         start, dir, quat, choice, parent);
                return whole + PlaceRunEndPost(choice, parent, start + dir * totalLength, quat);
            }

            // Split around a centred opening. Both halves are placed as ordinary runs, so the
            // modular/stretched behaviour is untouched — only where each run starts and stops.
            var half = openingWidth * 0.5f;
            var leftLength = totalLength * 0.5f - half;
            var rightStart = start + dir * (totalLength * 0.5f + half);
            var rightLength = totalLength - (totalLength * 0.5f + half);

            var pieces = PlaceEdgeRun(fencePrefab, pieceLength, leftLength,
                                      start, dir, quat, choice, parent);
            pieces += PlaceEdgeRun(fencePrefab, pieceLength, rightLength,
                                   rightStart, dir, quat, choice, parent);

            // A post on EACH side of the opening. The near one is the left run's own end post;
            // the far one has to be explicit, because the right run's end post lands at the far
            // corner of the edge. Without it the gap is flanked on one side only.
            pieces += PlaceRunEndPost(choice, parent, start + dir * leftLength, quat);
            pieces += PlaceRunEndPost(choice, parent, rightStart, quat);
            pieces += PlaceRunEndPost(choice, parent, start + dir * totalLength, quat);
            return pieces;
        }

        /// <summary>One straight run, using whichever strategy the style asked for.</summary>
        private static int PlaceEdgeRun(
            GameObject fencePrefab, float pieceLength, float runLength, Vector3 start, Vector3 dir,
            Quaternion quat, FenceChoice choice, Transform parent) =>
            choice.StretchToFit
                ? PlaceStretchedRun(fencePrefab, pieceLength, runLength, start, dir, quat, choice, parent)
                : PlaceModularRun(fencePrefab, pieceLength, runLength, start, dir, quat, choice, parent);

        /// <summary>
        ///     Orientation for a piece standing on a run: the prefab's local +X along the run
        ///     direction, which is the contract the Blender kits are built to.
        /// </summary>
        /// <remarks>
        ///     Shared rather than inlined at each call site because the perimeter path also has to
        ///     orient a column that flanks an entrance opening, and a second copy of this rule
        ///     would be a second thing to keep in step with the kits.
        /// </remarks>
        private static Quaternion EdgeRotation(float x0, float z0, float x1, float z1)
        {
            var dir = new Vector3(x1 - x0, 0f, z1 - z0).normalized;
            return Quaternion.LookRotation(dir, Vector3.up) * Quaternion.Euler(0f, 90f, 0f);
        }

        /// <summary>
        ///     Whole modules butt-jointed along the run, with whatever is left over squashed
        ///     into one final piece.
        /// </summary>
        private static int PlaceModularRun(
            GameObject fencePrefab, float pieceLength, float totalLength,
            Vector3 start, Vector3 dir, Quaternion quat, FenceChoice choice, Transform parent)
        {
            var fullPieces = Mathf.FloorToInt(totalLength / pieceLength);
            var remainder = totalLength - fullPieces * pieceLength;

            var pieces = 0;
            for (var i = 0; i < fullPieces; i++)
                pieces += InstantiatePiece(fencePrefab, start + dir * (pieceLength * (i + 0.5f)),
                                           quat, 1f, choice, parent);

            if (remainder > 0.05f)
                pieces += InstantiatePiece(
                    fencePrefab, start + dir * (fullPieces * pieceLength + remainder * 0.5f),
                    quat, remainder / pieceLength, choice, parent);

            return pieces;
        }

        /// <summary>
        ///     Every module stretched by the SAME small factor, so the run ends exactly on the
        ///     edge with no squashed leftover piece.
        /// </summary>
        /// <remarks>
        ///     The modular strategy puts the entire remainder into one piece. That is fine for a
        ///     panel whose length is not legible, and wrong for anything with a countable module:
        ///     a 3 m brick-and-railing wall carrying 24 bars, compressed to 1 m, crams them into
        ///     a third of the space and reads as a defect rather than as a fence.
        ///     <para>
        ///         Spreading the same leftover over the whole run changes each piece by
        ///         <c>remainder / (count * pieceLength)</c>. On a park perimeter a few hundred
        ///         metres long that is well under 1% — invisible on brick courses and bar spacing
        ///         alike. The trade is that no single piece is exactly <c>pieceLength</c>; for a
        ///         modular kit that is the better error.
        ///     </para>
        /// </remarks>
        private static int PlaceStretchedRun(
            GameObject fencePrefab, float pieceLength, float totalLength,
            Vector3 start, Vector3 dir, Quaternion quat, FenceChoice choice, Transform parent)
        {
            // Round, not Ceil: rounding keeps every piece within half a module of its true
            // length, whereas Ceil would compress a run that is a hair over N modules into N+1.
            var count = Mathf.Max(1, Mathf.RoundToInt(totalLength / pieceLength));
            var spacing = totalLength / count;

            var pieces = 0;
            for (var i = 0; i < count; i++)
                pieces += InstantiatePiece(fencePrefab, start + dir * (spacing * (i + 0.5f)),
                                           quat, spacing / pieceLength, choice, parent);

            return pieces;
        }

        /// <summary>
        ///     One placed module. <paramref name="xScale"/> is the piece's <em>target</em> X
        ///     scale, not a multiplier — the kit prefabs ship at scale 1.
        /// </summary>
        /// <remarks>
        ///     No per-piece undo: the parent Fences / DistrictLots container is registered once
        ///     per area, and undo of that container covers all fence children.
        /// </remarks>
        private static int InstantiatePiece(
            GameObject fencePrefab, Vector3 position, Quaternion quat, float xScale,
            FenceChoice choice, Transform parent)
        {
            var instance = PrefabUtility.InstantiatePrefab(fencePrefab, parent) as GameObject;
            if (instance == null) return 0;

            instance.transform.SetPositionAndRotation(position, quat);
            if (!Mathf.Approximately(xScale, 1f))
            {
                var scale = instance.transform.localScale;
                scale.x = xScale;
                instance.transform.localScale = scale;
            }

            ApplyShade(instance, choice.Shade);
            return 1;
        }

        /// <summary>
        ///     Overrides slot 0 of every renderer on a placed piece with the area's shade.
        /// </summary>
        /// <remarks>
        ///     Slot 0 only, and deliberately: on the chain-link panel slot 1 is the alpha-cutout
        ///     infill plane, and painting that with an opaque Colorbond colour would turn the mesh
        ///     into a solid sheet. Slot 0 is the structural surface on every kit prefab.
        /// </remarks>
        private static void ApplyShade(GameObject instance, Material shade)
        {
            if (shade == null) return;

            var renderers = instance.GetComponentsInChildren<Renderer>(true);
            for (var r = 0; r < renderers.Length; r++)
            {
                var shared = renderers[r].sharedMaterials;
                if (shared.Length == 0) continue;
                shared[0] = shade;
                renderers[r].sharedMaterials = shared;
            }
        }

        /// <summary>
        ///     Places the style's end post at the far end of the run, so a run never terminates
        ///     bare. Two runs meeting at a corner then land post-to-post rather than panel-to-panel.
        /// </summary>
        private static int PlaceRunEndPost(FenceChoice choice, Transform parent, Vector3 endPosition, Quaternion quat)
        {
            if (choice.EndPost == null) return 0;

            var post = PrefabUtility.InstantiatePrefab(choice.EndPost, parent) as GameObject;
            if (post == null) return 0;

            post.transform.SetPositionAndRotation(endPosition, quat);
            // The post takes the run's shade too, or a Colorbond run would terminate in a
            // galvanised-grey post and read as a different fence.
            ApplyShade(post, choice.Shade);
            return 1;
        }

        private static float ResolveFencePieceLength(GameObject fencePrefab)
        {
            if (fencePrefab == null) return 0f;

            if (FencePieceLengthCache.TryGetValue(fencePrefab, out var cached))
                return cached;

            var length = MeasureFenceSocketSpan(fencePrefab);
            if (length < 0.01f) length = EstimateFencePrefabLength(fencePrefab);
            if (length < 0.01f) length = 1f;

            FencePieceLengthCache[fencePrefab] = length;
            return length;
        }

        private static float MeasureFenceSocketSpan(GameObject prefab)
        {
            if (prefab == null) return 0f;

            var left = prefab.transform.Find("SnapSocket_Left");
            var right = prefab.transform.Find("SnapSocket_Right");
            if (left == null || right == null) return 0f;

            return Mathf.Abs(right.localPosition.x - left.localPosition.x);
        }

        private static GameObject ResolveProxyFence(GameObject original)
        {
            if (original == null) return null;

            var originalPath = AssetDatabase.GetAssetPath(original);
            if (string.IsNullOrEmpty(originalPath)) return null;

            var dir = System.IO.Path.GetDirectoryName(originalPath).Replace('\\', '/');
            var name = System.IO.Path.GetFileNameWithoutExtension(originalPath);
            var proxyPath = dir + "/Proxies/" + name + "_Proxy.prefab";

            return AssetDatabase.LoadAssetAtPath<GameObject>(proxyPath);
        }

        private static float EstimateFencePrefabLength(GameObject prefab)
        {
            if (prefab == null) return 1f;

            var renderers = prefab.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return 1f;

            var bounds = renderers[0].bounds;
            for (var i = 1; i < renderers.Length; i++)
                bounds.Encapsulate(renderers[i].bounds);

            return Mathf.Max(0.5f, bounds.size.x);
        }
    }
}
#endif
