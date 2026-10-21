#if UNITY_EDITOR
// UmaGarmentFit.QueryLog.cs
// Partial of UmaGarmentFit: per-pass body-query attribution.
//
// WHY. The fit answers every question through UmaBodySurfaceQuery, and a run measured 476,214 queries costing 52 seconds -
// 89% of the whole pipeline. A single number for the fit says nothing about WHICH pass to fix, and guessing has already
// been wrong twice here (the facet skip was expected to be cheap, and the coverage pass was expected to be the expensive
// one when it was actually the query's far path). This records how many queries each pass issues, so the next
// optimisation targets a measured pass rather than a plausible one.
//
// It is a diagnostic, so it costs one static list and two method calls per pass, and is only read when a stage asks for
// it.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class UmaGarmentFit
    {
        /// <summary>Queries issued by each pass during the last <see cref="TryFit" />, as "label=count" entries.</summary>
        public static readonly List<string> QueryLog = new();

        /// <summary>
        ///     When true, <see cref="TryFit" /> keeps a copy of the vertices after every pass. The fit's effect is a
        ///     SEQUENCE of deformations, and reviewing it from the finished mesh cannot say which pass moved a vertex into
        ///     the wrong place - the armpit has been wrong at three different points in that sequence at different times.
        /// </summary>
        public static bool CapturePasses;

        /// <summary>One captured pass: a label and the mesh state right after it.</summary>
        public sealed class PassSnapshot
        {
            public string Label;
            public Vector3[] Vertices;

            /// <summary>
            ///     The triangle list as it stood after this pass, NOT the final one. The fit rewinds triangles, appends hole
            ///     fills and drops degenerates, so a panel drawn with the final list over an earlier pass's vertices draws
            ///     those rewound triangles backwards - and a single-sided material makes them invisible, which is why the
            ///     "base" panel came out with black see-through patches on a mesh that measures 0% flipped.
            /// </summary>
            public int[] Triangles;
        }

        /// <summary>Snapshots from the last captured run, in pass order.</summary>
        public static readonly List<PassSnapshot> Snapshots = new();

        private static long _queryMark;

        private static void BeginQueryLog()
        {
            QueryLog.Clear();
            Snapshots.Clear();
            _queryMark = UmaBodySurfaceQuery.Queries;
        }

        private static void Lap(string label, Vector3[] vertices = null, int[] triangles = null)
        {
            var now = UmaBodySurfaceQuery.Queries;
            QueryLog.Add(label + "=" + (now - _queryMark));
            _queryMark = now;

            if (!CapturePasses || vertices == null) return;

            Snapshots.Add(new PassSnapshot
            {
                Label = label,
                Vertices = (Vector3[])vertices.Clone(),
                Triangles = triangles != null ? (int[])triangles.Clone() : null
            });
        }
    }
}
#endif
