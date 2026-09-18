using System;
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.World.CityPipeline.WorldBuilder
{
    /// <summary>
    /// Nested data types for <see cref="InlandWaterFootprintPlan"/>. Split out of
    /// <c>InlandWaterFootprintPlan.Core.cs</c> so that file stays inside the project's 500-line limit.
    /// </summary>
    public sealed partial class InlandWaterFootprintPlan
    {
        public enum FeatureKind : byte
        {
            River = 0,
            Lake = 1
        }

        /// <summary>Why a control point exists. Pinned roles survive simplification.</summary>
        [Flags]
        public enum PointRole : byte
        {
            None = 0,
            Source = 1 << 0,
            /// <summary>
            ///     Marks the TERMINAL control of a run, whether that end is the sea, a lake, or a city-pad
            ///     boundary. It is a role, not a claim about the ocean: only <c>RiverPolyline.HasOceanMouth</c>
            ///     says whether the end is actually the sea, and only that gates the sea-level clamp.
            /// </summary>
            Mouth = 1 << 1,
            Junction = 1 << 2,
            LakeConnection = 1 << 3,
            MajorBend = 1 << 4,
            WidthExtremum = 1 << 5,
            ElevationTransition = 1 << 6,
            /// <summary>Added while fitting/repairing; free to be simplified away later.</summary>
            Inserted = 1 << 7
        }

        /// <summary>
        ///     Roles that must not be removed by control-point simplification.
        /// </summary>
        /// <remarks>
        ///     <c>ElevationTransition</c> is deliberately NOT pinned. It is stamped by a flat
        ///     <see cref="ElevationTransitionMeters" /> drop across a segment, which on steep monotonic terrain
        ///     tags nearly every control - and a tagged control can never be simplified, so the configured
        ///     <c>minPointSpacing</c>/<c>maxPointSpacing</c> was unreachable and reaches shipped with hundreds of
        ///     controls at roughly one cell of pitch.
        ///     <para>
        ///     The role is still STAMPED, because it still drives fit and waterfall decisions; those controls are
        ///     simply subject to the same combined lateral/height/width error bounds as any other control now.
        ///     </para>
        ///     <para>
        ///     Endpoints need no role to survive: <c>CollectPinnedIndices</c> already pins the first and last
        ///     control of a run in addition to whatever this mask keeps.
        ///     </para>
        /// </remarks>
        public const PointRole PinnedRoleMask =
            PointRole.Source | PointRole.Mouth | PointRole.Junction |
            PointRole.LakeConnection | PointRole.MajorBend |
            PointRole.WidthExtremum;

        /// <summary>Turn angle above which a river vertex counts as a major bend.</summary>
        public const float MajorBendDegrees = 25f;

        /// <summary>Minimum vertical step over a segment that counts as an elevation transition.</summary>
        public const float ElevationTransitionMeters = 2f;

        [Serializable]
        public sealed class Feature
        {
            /// <summary>
            ///     Identity of THIS feature. For a lake it is the lake id. For a river RUN it is the run id, which
            ///     is distinct per run - see <see cref="SourceRiverStableId"/> for the logical river it belongs to.
            /// </summary>
            public ulong StableId;

            /// <summary>
            ///     The logical river this feature is a run of, i.e. the owning <c>RiverPolyline.StableId</c>. Zero
            ///     for lakes and for features that are not runs of anything. A river split by city-pad protection
            ///     produces several runs that all share this id and differ in <see cref="StableId"/>.
            /// </summary>
            public ulong SourceRiverStableId;

            /// <summary>
            ///     Position of this run within its source river, in upstream-to-mouth order. Meaningless when
            ///     <see cref="SourceRiverStableId"/> is zero.
            /// </summary>
            public int RunIndex;

            /// <summary>Number of runs the source river was split into. Zero when this is not a river run.</summary>
            public int RunCount;

            public FeatureKind Kind;
            public bool Closed;
            public readonly List<Point> Points = new();
            public float SurfaceWorldY;

            public bool IsRiver => Kind == FeatureKind.River;

            /// <summary>True when this feature is one run of a logical river that was split into several.</summary>
            public bool IsRiverRun => Kind == FeatureKind.River && SourceRiverStableId != 0UL;

            /// <summary>
            /// Resolves a source <see cref="RiverPolyline"/> index to its control point. River points
            /// are reordered upstream-to-mouth and the list is then simplified, spaced and repaired, so
            /// this scans rather than caching a map that any edit would invalidate (build-time only).
            /// </summary>
            public bool TryGetPointBySourceIndex(int sourceIndex, out Point point)
            {
                for (var i = 0; i < Points.Count; i++)
                {
                    if (Points[i].SourceIndex != sourceIndex)
                        continue;
                    point = Points[i];
                    return true;
                }

                point = null;
                return false;
            }
        }
    }
}
