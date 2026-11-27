using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>What a planned fence piece is, so its caller can pick the prefab to instantiate.</summary>
    public enum CityFencePieceRole
    {
        Panel,
        EndPost,
        GatePost
    }

    /// <summary>One fence piece in world space: the live pass instantiates it, the preview writes it.</summary>
    public readonly struct CityFencePiece
    {
        public readonly CityFencePieceRole Role;
        public readonly Vector3 Position;
        public readonly float YawDegrees;
        public readonly float ScaleX;

        public CityFencePiece(CityFencePieceRole role, Vector3 position, float yawDegrees, float scaleX)
        {
            Role = role;
            Position = position;
            YawDegrees = yawDegrees;
            ScaleX = scaleX;
        }
    }

    /// <summary>The lot fields the live fence pass reads, copied as plain values.</summary>
    public struct CityFenceLot
    {
        public Rect Bounds;
        public BlockFace? FrontFace;
        public bool IsResidentialFrontage;
        public bool IsCurvedLot;
        public bool IsCornerLot;
        public IReadOnlyList<Vector2> ClippedOutline;
        public (Vector2 Start, Vector2 End)? FrontageEdge;
    }

    /// <summary>The per-area fence choice without prefab or material references.</summary>
    public struct CityFenceStyle
    {
        public float PieceLength;
        public bool StretchToFit;
        public bool EdgeOpenings;
        public float OpeningWidth;
        public bool HasEndPost;
    }

    /// <summary>
    ///     The scene-free half of fence placement: edge choice, gate cuts, run split and piece maths. The
    ///     editor builder measures prefabs, then instantiates the pieces this returns in the same order.
    /// </summary>
    public static class CityLotFencePlanner
    {
        private const float GateSampleStepMeters = 0.25f;
        private const float GateTrimMeters = 0.3f;
        private const float MinStubMeters = 0.6f;

        // Fence placement is single-threaded and non-reentrant, as in the live builder.
        private static readonly List<CityLotFenceEdgeUtility.FenceEdgeSegment> EdgeScratch = new();
        private static readonly List<CityLotFenceEdgeUtility.FenceEdgeSegment> RunScratch = new();
        private static readonly List<CityLotFenceEdgeUtility.FenceEdgeSegment> PlanRunScratch = new();

        /// <summary>
        ///     Appends the pieces for one lot. <paramref name="gateAt" /> is the driveway/door-path probe
        ///     (null means no cuts), and <paramref name="stampFence" /> lets the live grid record a kept run.
        /// </summary>
        public static void PlanLot(
            List<CityFencePiece> pieces,
            CityFenceLot lot,
            CityFenceStyle style,
            Rect blockBounds,
            IReadOnlyList<Vector2> outline,
            bool fenceAllEdges,
            float groundY,
            HashSet<string> placedEdges,
            Func<Vector2, bool> gateAt,
            Action<Vector2, Vector2> stampFence = null)
        {
            if (pieces == null)
                return;

            var runs = PlanRunScratch;
            runs.Clear();
            PlanLotRuns(runs, lot, blockBounds, outline, fenceAllEdges, placedEdges, gateAt);
            for (var i = 0; i < runs.Count; i++)
            {
                var run = runs[i];
                stampFence?.Invoke(run.Start, run.End);
                ExpandRun(run, pieces, style, groundY);
            }
        }

        /// <summary>
        ///     Appends the kept, gate-cut straight runs for one lot, in the order <see cref="PlanLot" />
        ///     expands them.
        /// </summary>
        public static void PlanLotRuns(
            List<CityLotFenceEdgeUtility.FenceEdgeSegment> runs,
            CityFenceLot lot,
            Rect blockBounds,
            IReadOnlyList<Vector2> outline,
            bool fenceAllEdges,
            HashSet<string> placedEdges,
            Func<Vector2, bool> gateAt)
        {
            if (runs == null)
                return;

            var edges = EdgeScratch;
            edges.Clear();
            AppendLotEdges(lot, blockBounds, outline, fenceAllEdges, edges);
            for (var i = 0; i < edges.Count; i++)
                PlanEdgeRuns(edges[i], runs, placedEdges, gateAt);
        }

        /// <summary>The live area resolution's deterministic variant index (kept in step with the config).</summary>
        public static int PickVariantIndex(int seed, string areaName, int ruleIndex, int salt, int count)
        {
            if (count <= 1)
                return 0;

            unchecked
            {
                var h = seed * 397 ^ (ruleIndex * 31 + salt);
                if (!string.IsNullOrEmpty(areaName))
                    for (var i = 0; i < areaName.Length; i++)
                        h = h * 31 + areaName[i];

                // Positive modulo: int.MinValue has no positive counterpart.
                if (h == int.MinValue)
                    return 0;
                return Math.Abs(h) % count;
            }
        }

        /// <summary>
        ///     True when the two edges are the same frontage span. Public because the legacy fence-run
        ///     export in the offline map review still calls it.
        /// </summary>
        public static bool IsSameFrontageEdge(Vector2 start, Vector2 end, (Vector2 Start, Vector2 End) frontage)
        {
            const float limit = 0.05f * 0.05f;
            return ((start - frontage.Start).sqrMagnitude <= limit && (end - frontage.End).sqrMagnitude <= limit) ||
                   ((start - frontage.End).sqrMagnitude <= limit && (end - frontage.Start).sqrMagnitude <= limit);
        }

        private static void AppendLotEdges(
            CityFenceLot lot, Rect blockBounds, IReadOnlyList<Vector2> outline, bool fenceAllEdges,
            List<CityLotFenceEdgeUtility.FenceEdgeSegment> edges)
        {
            if (!fenceAllEdges && lot.IsResidentialFrontage &&
                lot.ClippedOutline is { Count: >= 3 } polygon && lot.FrontageEdge is { } frontage)
            {
                AppendFrontageEdges(polygon, frontage, edges);
                return;
            }

            if ((lot.IsCurvedLot || lot.IsCornerLot) && lot.ClippedOutline != null &&
                lot.ClippedOutline.Count >= 3)
            {
                CityLotFenceEdgeUtility.AppendCurvedLotFenceEdges(lot.ClippedOutline, outline, edges, fenceAllEdges);
                return;
            }

            CityLotFenceEdgeUtility.AppendRectLotFenceEdges(lot.Bounds, blockBounds, edges, fenceAllEdges, lot.FrontFace);
        }

        private static void AppendFrontageEdges(
            IReadOnlyList<Vector2> polygon, (Vector2 Start, Vector2 End) frontage,
            List<CityLotFenceEdgeUtility.FenceEdgeSegment> edges)
        {
            for (var i = 0; i < polygon.Count; i++)
            {
                var start = polygon[i];
                var end = polygon[(i + 1) % polygon.Count];
                if (IsSameFrontageEdge(start, end, frontage))
                    continue;
                edges.Add(new CityLotFenceEdgeUtility.FenceEdgeSegment(start.x, start.y, end.x, end.y));
            }
        }

        private static void PlanEdgeRuns(
            CityLotFenceEdgeUtility.FenceEdgeSegment edge,
            List<CityLotFenceEdgeUtility.FenceEdgeSegment> runs,
            HashSet<string> placedEdges, Func<Vector2, bool> gateAt)
        {
            var key = EdgeKey(edge);
            if (placedEdges != null && !placedEdges.Add(key))
                return;

            var uncovered = CityFenceLineCoverage.SubtractCovered(placedEdges, edge);
            for (var i = 0; i < uncovered.Count; i++)
            {
                var gated = CutAtGates(uncovered[i], gateAt);
                for (var r = 0; r < gated.Count; r++)
                    runs.Add(gated[r]);
            }
        }

        private static string EdgeKey(CityLotFenceEdgeUtility.FenceEdgeSegment edge)
        {
            var ax = edge.X0 < edge.X1 ? edge.X0 : edge.X1;
            var bx = edge.X0 < edge.X1 ? edge.X1 : edge.X0;
            var az = edge.Z0 < edge.Z1 ? edge.Z0 : edge.Z1;
            var bz = edge.Z0 < edge.Z1 ? edge.Z1 : edge.Z0;
            return Mathf.RoundToInt(ax * 10f) + "," + Mathf.RoundToInt(az * 10f) + "-"
                   + Mathf.RoundToInt(bx * 10f) + "," + Mathf.RoundToInt(bz * 10f);
        }

        /// <summary>
        ///     Split one uncovered straight run into the parts not over a driveway or door path. An
        ///     ungated edge comes back byte-identical, so no-gate edges keep the live fence unchanged.
        /// </summary>
        private static List<CityLotFenceEdgeUtility.FenceEdgeSegment> CutAtGates(
            CityLotFenceEdgeUtility.FenceEdgeSegment edge, Func<Vector2, bool> gateAt)
        {
            var runs = RunScratch;
            runs.Clear();
            if (gateAt == null)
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

            var steps = Mathf.Max(1, Mathf.CeilToInt(length / GateSampleStepMeters));
            var runStart = -1f;
            var trimRunStart = false;
            var sawGate = false;
            for (var i = 0; i <= steps; i++)
            {
                var at = i == steps ? length : Mathf.Min(i * GateSampleStepMeters, length);
                if (gateAt(start + dir * at))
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

            // The final sample is always exactly `length`, so this is only a future-edit guard.
            if (runStart >= 0f)
                EmitGateRun(runs, start, end, dir, length, runStart, length, trimRunStart, false);

            // No gate on this edge: hand back the original segment untouched, including a sub-0.6 m edge.
            if (!sawGate)
            {
                runs.Clear();
                runs.Add(edge);
            }

            return runs;
        }

        private static void EmitGateRun(
            List<CityLotFenceEdgeUtility.FenceEdgeSegment> runs, Vector2 start, Vector2 end,
            Vector2 dir, float length, float runStart, float runEnd, bool trimStart, bool trimEnd)
        {
            var runBegin = trimStart ? runStart + GateTrimMeters : runStart;
            var runLimit = trimEnd ? runEnd - GateTrimMeters : runEnd;
            if (runLimit - runBegin < MinStubMeters)
                return;

            var a = runBegin <= 0f ? start : start + dir * runBegin;
            var b = runLimit >= length ? end : start + dir * runLimit;
            runs.Add(new CityLotFenceEdgeUtility.FenceEdgeSegment(a.x, a.y, b.x, b.y));
        }

        /// <summary>Expands one straight fence run into the pieces the live builder instantiates.</summary>
        public static void ExpandRun(
            CityLotFenceEdgeUtility.FenceEdgeSegment run, List<CityFencePiece> pieces, CityFenceStyle style,
            float groundY)
        {
            if (style.PieceLength < 0.01f)
                style.PieceLength = 1f;

            var x0 = run.X0;
            var z0 = run.Z0;
            var x1 = run.X1;
            var z1 = run.Z1;

            var totalLength = Mathf.Max(0.5f, Vector2.Distance(new Vector2(x0, z0), new Vector2(x1, z1)));
            var dir = new Vector3(x1 - x0, 0f, z1 - z0).normalized;
            var yaw = EdgeYaw(dir);
            var start = new Vector3(x0, groundY, z0);

            var openingWidth = style.EdgeOpenings ? Mathf.Max(0f, style.OpeningWidth) : 0f;
            var minFlank = Mathf.Max(1f, style.PieceLength * 2f);
            if (openingWidth <= 0.01f || totalLength < openingWidth + minFlank * 2f)
            {
                AddRun(pieces, style, start, dir, yaw, totalLength);
                AddPost(pieces, style, CityFencePieceRole.EndPost, start + dir * totalLength, yaw);
                return;
            }

            var half = openingWidth * 0.5f;
            var leftLength = totalLength * 0.5f - half;
            var rightStart = start + dir * (totalLength * 0.5f + half);
            var rightLength = totalLength - (totalLength * 0.5f + half);

            AddRun(pieces, style, start, dir, yaw, leftLength);
            AddRun(pieces, style, rightStart, dir, yaw, rightLength);
            AddPost(pieces, style, CityFencePieceRole.GatePost, start + dir * leftLength, yaw);
            AddPost(pieces, style, CityFencePieceRole.GatePost, rightStart, yaw);
            AddPost(pieces, style, CityFencePieceRole.EndPost, start + dir * totalLength, yaw);
        }

        /// <summary>Moves each piece from <paramref name="from"/> onto the ground under its own XZ.</summary>
        public static void DropToGround(
            List<CityFencePiece> pieces, int from, Func<Vector2, float> groundAt, float lift)
        {
            if (pieces == null || groundAt == null)
                return;

            for (var i = Math.Max(0, from); i < pieces.Count; i++)
            {
                var piece = pieces[i];
                var y = groundAt(new Vector2(piece.Position.x, piece.Position.z));
                if (float.IsNaN(y))
                    continue;
                pieces[i] = new CityFencePiece(piece.Role,
                    new Vector3(piece.Position.x, y + lift, piece.Position.z), piece.YawDegrees, piece.ScaleX);
            }
        }

        private static void AddRun(
            List<CityFencePiece> pieces, CityFenceStyle style, Vector3 start, Vector3 dir, float yaw,
            float runLength)
        {
            if (style.StretchToFit)
            {
                AddStretchedRun(pieces, style, start, dir, yaw, runLength);
                return;
            }

            AddModularRun(pieces, style, start, dir, yaw, runLength);
        }

        private static void AddModularRun(
            List<CityFencePiece> pieces, CityFenceStyle style, Vector3 start, Vector3 dir, float yaw,
            float totalLength)
        {
            var fullPieces = Mathf.FloorToInt(totalLength / style.PieceLength);
            var remainder = totalLength - fullPieces * style.PieceLength;
            for (var i = 0; i < fullPieces; i++)
                AddPanel(pieces, start + dir * (style.PieceLength * (i + 0.5f)), yaw, 1f);

            if (remainder > 0.05f)
                AddPanel(pieces, start + dir * (fullPieces * style.PieceLength + remainder * 0.5f), yaw,
                    remainder / style.PieceLength);
        }

        private static void AddStretchedRun(
            List<CityFencePiece> pieces, CityFenceStyle style, Vector3 start, Vector3 dir, float yaw,
            float totalLength)
        {
            var count = Mathf.Max(1, Mathf.RoundToInt(totalLength / style.PieceLength));
            var spacing = totalLength / count;
            for (var i = 0; i < count; i++)
                AddPanel(pieces, start + dir * (spacing * (i + 0.5f)), yaw, spacing / style.PieceLength);
        }

        private static void AddPanel(List<CityFencePiece> pieces, Vector3 position, float yaw, float scaleX) =>
            pieces.Add(new CityFencePiece(CityFencePieceRole.Panel, position, yaw, scaleX));

        private static void AddPost(
            List<CityFencePiece> pieces, CityFenceStyle style, CityFencePieceRole role, Vector3 position, float yaw)
        {
            if (!style.HasEndPost)
                return;
            pieces.Add(new CityFencePiece(role, position, yaw, 1f));
        }

        /// <summary>The run direction's yaw, matching EdgeRotation's LookRotation(dir) * Euler(0, 90, 0).</summary>
        private static float EdgeYaw(Vector3 dir)
        {
            var yaw = Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg + 90f;
            yaw %= 360f;
            return yaw < 0f ? yaw + 360f : yaw;
        }
    }
}
