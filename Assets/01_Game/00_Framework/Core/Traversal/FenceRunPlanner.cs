// Fence run planning: classify real kit piece names, merge collinear panels into bounded runs.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Traversal
{
    public enum FencePieceKind
    {
        PanelTimber,
        PanelSheet,
        PanelChainlink,
        Barbed,
        Gate,
        Post,
        Rail,
        Unknown
    }

    /// <summary>One placed fence piece; Center is the piece centre, Along its planar unit axis.</summary>
    public struct FencePieceInput
    {
        public Vector3 Center;
        public Vector3 Along;
        public float Length;
        public float Height;
        public FencePieceKind Kind;
    }

    /// <summary>A merged straight fence run from Start to End with a planar unit normal.</summary>
    public struct FenceRun
    {
        public Vector3 Start;
        public Vector3 End;
        public Vector3 Normal;
        public float Height;
        public FenceMaterial Material;
        public int PieceCount;
    }

    /// <summary>Maps Unity instance names (including " (12)" suffixes) to kit piece kinds.</summary>
    public static class FencePieceClassifier
    {
        /// <summary>Barbed is checked before chain-link so the topping never reads as a plain panel.</summary>
        public static FencePieceKind FromName(string name)
        {
            if (string.IsNullOrEmpty(name))
            {
                return FencePieceKind.Unknown;
            }

            if (Contains(name, "Post")) return FencePieceKind.Post;
            if (Contains(name, "Rail")) return FencePieceKind.Rail;
            if (Contains(name, "Gate")) return FencePieceKind.Gate;
            if (Contains(name, "Barbed")) return FencePieceKind.Barbed;
            if (Contains(name, "Chainlink")) return FencePieceKind.PanelChainlink;
            if (Contains(name, "Paling")) return FencePieceKind.PanelTimber;
            if (Contains(name, "Sheet")) return FencePieceKind.PanelSheet;
            return FencePieceKind.Unknown;
        }

        private static bool Contains(string text, string token)
        {
            return text.IndexOf(token, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    /// <summary>
    ///     Deterministic, allocation-light planner. Only panels at or below the Fence height class run.
    ///     Plan is O(n^2) in its input. That cost is accepted only for small inputs: the host calls it
    ///     per 32 m grid cell (see <see cref="FenceCellPartition" />), never once over the whole world.
    /// </summary>
    public static class FenceRunPlanner
    {
        private const float Epsilon = 1e-4f;

        /// <summary>Merges panels into runs, reusing <paramref name="scratch"/>; the result is independent of input order.</summary>
        public static void Plan(
            IReadOnlyList<FencePieceInput> pieces,
            List<FenceRun> output,
            List<int> scratch,
            TraversalTuning tuning)
        {
            output.Clear();
            scratch.Clear();
            if (pieces == null || pieces.Count == 0)
            {
                return;
            }

            for (var i = 0; i < pieces.Count; i++)
            {
                if (IsRunPanel(pieces[i], tuning))
                {
                    scratch.Add(i);
                }
            }

            if (scratch.Count == 0)
            {
                return;
            }

            scratch.Sort((left, right) => Compare(pieces[left], pieces[right]));
            var used = new bool[pieces.Count];
            var cluster = new List<int>(scratch.Count);
            var cosLimit = MathF.Cos(tuning.CollinearAngleDegrees * MathF.PI / 180f);

            for (var seedSlot = 0; seedSlot < scratch.Count; seedSlot++)
            {
                var seedIndex = scratch[seedSlot];
                if (used[seedIndex])
                {
                    continue;
                }

                var seed = pieces[seedIndex];
                var direction = Canonical(seed.Along);
                var normal = new Vector3(-direction.z, 0f, direction.x);
                CollectCluster(pieces, scratch, used, cluster, seed, direction, normal, cosLimit, tuning);
                cluster.Sort((left, right) => CompareAlong(pieces[left], pieces[right], seed.Center, direction));
                EmitRuns(pieces, cluster, used, output, seed, direction, normal, tuning);
            }
        }

        private static void CollectCluster(
            IReadOnlyList<FencePieceInput> pieces,
            List<int> scratch,
            bool[] used,
            List<int> cluster,
            in FencePieceInput seed,
            Vector3 direction,
            Vector3 normal,
            float cosLimit,
            TraversalTuning tuning)
        {
            cluster.Clear();
            var material = MaterialOf(seed.Kind);
            for (var j = 0; j < scratch.Count; j++)
            {
                var index = scratch[j];
                if (used[index])
                {
                    continue;
                }

                var candidate = pieces[index];
                if (MaterialOf(candidate.Kind) != material)
                {
                    continue;
                }

                var candidateDirection = Canonical(candidate.Along);
                if (Vector3.Dot(direction, candidateDirection) < cosLimit)
                {
                    continue;
                }

                var offset = Planar(candidate.Center - seed.Center);
                if (MathF.Abs(Vector3.Dot(offset, normal)) > tuning.PerpendicularOffset + Epsilon)
                {
                    continue;
                }

                cluster.Add(index);
            }
        }

        private static void EmitRuns(
            IReadOnlyList<FencePieceInput> pieces,
            List<int> cluster,
            bool[] used,
            List<FenceRun> output,
            in FencePieceInput seed,
            Vector3 direction,
            Vector3 normal,
            TraversalTuning tuning)
        {
            var first = 0;
            while (first < cluster.Count)
            {
                var firstPiece = pieces[cluster[first]];
                var firstProjection = ProjectAlong(firstPiece.Center - seed.Center, direction);
                var runStart = firstProjection - (firstPiece.Length * 0.5f);
                var runEnd = firstProjection + (firstPiece.Length * 0.5f);
                var extent = new RunExtent
                {
                    Start = runStart,
                    End = runEnd,
                    HeightSum = firstPiece.Height,
                    Count = 1
                };
                var next = ExtendRun(pieces, cluster, first + 1, seed.Center, direction, normal, tuning, ref extent);

                output.Add(new FenceRun
                {
                    Start = seed.Center + (direction * extent.Start),
                    End = seed.Center + (direction * extent.End),
                    Normal = normal,
                    Height = extent.HeightSum / extent.Count,
                    Material = MaterialOf(firstPiece.Kind),
                    PieceCount = extent.Count
                });

                for (var mark = first; mark < next; mark++)
                {
                    used[cluster[mark]] = true;
                }

                first = next;
            }
        }

        /// <summary>Growing extent of one run while its pieces are merged; values are along <c>direction</c> from the seed centre.</summary>
        private struct RunExtent
        {
            public float Start;
            public float End;
            public float HeightSum;
            public int Count;
        }

        /// <summary>
        ///     Extends <paramref name="extent" /> with consecutive collinear pieces from <paramref name="from" />
        ///     and returns the index of the first piece that did not join the run.
        /// </summary>
        private static int ExtendRun(
            IReadOnlyList<FencePieceInput> pieces,
            List<int> cluster,
            int from,
            Vector3 seedCenter,
            Vector3 direction,
            Vector3 normal,
            TraversalTuning tuning,
            ref RunExtent extent)
        {
            var next = from;
            for (; next < cluster.Count; next++)
            {
                var piece = pieces[cluster[next]];
                var pieceStart = ProjectAlong(piece.Center - seedCenter, direction) - (piece.Length * 0.5f);
                var pieceEnd = pieceStart + piece.Length;
                if (pieceStart - extent.End > tuning.EndGap + Epsilon)
                {
                    break;
                }

                if (HasBlockerBetween(pieces, seedCenter, direction, normal, extent.End, pieceStart, tuning))
                {
                    break;
                }

                var mergedEnd = pieceEnd > extent.End ? pieceEnd : extent.End;
                if (mergedEnd - extent.Start > tuning.MaxRunWidth + Epsilon)
                {
                    break;
                }

                extent.End = mergedEnd;
                extent.HeightSum += piece.Height;
                extent.Count++;
            }

            return next;
        }

        private static bool HasBlockerBetween(
            IReadOnlyList<FencePieceInput> pieces,
            Vector3 origin,
            Vector3 direction,
            Vector3 normal,
            float fromProjection,
            float toProjection,
            TraversalTuning tuning)
        {
            var maxPerpendicular = tuning.PerpendicularOffset + 1f;
            for (var i = 0; i < pieces.Count; i++)
            {
                var piece = pieces[i];
                if (piece.Kind != FencePieceKind.Gate && piece.Kind != FencePieceKind.Barbed)
                {
                    continue;
                }

                var offset = Planar(piece.Center - origin);
                if (MathF.Abs(Vector3.Dot(offset, normal)) > maxPerpendicular)
                {
                    continue;
                }

                var projection = ProjectAlong(offset, direction);
                var blockerStart = projection - (piece.Length * 0.5f);
                var blockerEnd = projection + (piece.Length * 0.5f);
                if (blockerEnd < fromProjection - tuning.EndGap || blockerStart > toProjection + tuning.EndGap)
                {
                    continue;
                }

                return true;
            }

            return false;
        }

        private static bool IsRunPanel(in FencePieceInput piece, TraversalTuning tuning)
        {
            var isPanel = piece.Kind == FencePieceKind.PanelTimber
                || piece.Kind == FencePieceKind.PanelSheet
                || piece.Kind == FencePieceKind.PanelChainlink;
            return isPanel && piece.Length > 0f && piece.Height <= tuning.FenceHeightClass + Epsilon;
        }

        private static FenceMaterial MaterialOf(FencePieceKind kind)
        {
            return kind switch
            {
                FencePieceKind.PanelSheet => FenceMaterial.Sheet,
                FencePieceKind.PanelChainlink => FenceMaterial.Chainlink,
                _ => FenceMaterial.Timber
            };
        }

        private static int Compare(FencePieceInput left, FencePieceInput right)
        {
            var leftMaterial = (int)MaterialOf(left.Kind);
            var rightMaterial = (int)MaterialOf(right.Kind);
            if (leftMaterial != rightMaterial) return leftMaterial.CompareTo(rightMaterial);

            var leftDirection = Canonical(left.Along);
            var rightDirection = Canonical(right.Along);
            var byX = leftDirection.x.CompareTo(rightDirection.x);
            if (byX != 0) return byX;
            var byZ = leftDirection.z.CompareTo(rightDirection.z);
            if (byZ != 0) return byZ;

            var leftAlong = ProjectAlong(left.Center, leftDirection);
            var rightAlong = ProjectAlong(right.Center, rightDirection);
            var byAlong = leftAlong.CompareTo(rightAlong);
            if (byAlong != 0) return byAlong;

            var byCenterX = left.Center.x.CompareTo(right.Center.x);
            if (byCenterX != 0) return byCenterX;
            var byCenterZ = left.Center.z.CompareTo(right.Center.z);
            if (byCenterZ != 0) return byCenterZ;
            var byCenterY = left.Center.y.CompareTo(right.Center.y);
            return byCenterY != 0 ? byCenterY : left.Length.CompareTo(right.Length);
        }

        private static int CompareAlong(
            FencePieceInput left,
            FencePieceInput right,
            Vector3 origin,
            Vector3 direction)
        {
            var byProjection = ProjectAlong(left.Center - origin, direction)
                .CompareTo(ProjectAlong(right.Center - origin, direction));
            if (byProjection != 0) return byProjection;

            var byX = left.Center.x.CompareTo(right.Center.x);
            if (byX != 0) return byX;
            var byZ = left.Center.z.CompareTo(right.Center.z);
            if (byZ != 0) return byZ;
            var byY = left.Center.y.CompareTo(right.Center.y);
            return byY != 0 ? byY : left.Length.CompareTo(right.Length);
        }

        /// <summary>Planar unit direction with a stable sign, so antiparallel neighbours read as one line.</summary>
        private static Vector3 Canonical(Vector3 along)
        {
            var planar = Planar(along);
            var magnitude = planar.magnitude;
            if (magnitude < Epsilon)
            {
                return Vector3.forward;
            }

            var direction = planar / magnitude;
            if (direction.x < -Epsilon || (MathF.Abs(direction.x) <= Epsilon && direction.z < 0f))
            {
                direction = -direction;
            }

            return direction;
        }

        private static Vector3 Planar(Vector3 value)
        {
            return new Vector3(value.x, 0f, value.z);
        }

        private static float ProjectAlong(Vector3 value, Vector3 direction)
        {
            return (value.x * direction.x) + (value.z * direction.z);
        }
    }
}
