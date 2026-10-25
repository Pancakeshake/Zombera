#if UNITY_EDITOR
// UmaFitAcceptance.Result.cs
// Partial of UmaFitAcceptance: the verdict, every number behind it, and how it is printed.
//
// SPLIT OUT BY SIZE, not by function: the gate grew past the 500-line limit in one file, and the Result type is the
// natural seam - it is data plus formatting, with no measurement in it. Keeping it separate also means the report text
// can be read without scrolling past the passes that produce it, which matters because the report is the interface:
// every run prints it, pass or fail.
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class UmaFitAcceptance
    {        /// <summary>Every measurement one run produced, whether it passed or not.</summary>
        public sealed class Result
        {
            public int VertexCount { get; set; }
            public int TriangleCount { get; set; }

            public int Penetrating { get; set; }
            public float MaxPenetrationMetres { get; set; }
            public int Suspended { get; set; }
            public float MaxSuspensionMetres { get; set; }
            public int ChordTriangles { get; set; }
            public float MaxChordDepthMetres { get; set; }

            /// <summary>
            ///     Where the chords are. The armpit and the waist read identically as a count and not at all as a box,
            ///     which is the difference between a fix and a guess.
            /// </summary>
            public Vector3 ChordBoundsMin { get; set; } = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);

            public Vector3 ChordBoundsMax { get; set; } = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            public Vector3 WorstChordPoint { get; set; }

            /// <summary>
            ///     Chords on triangles WIDER than the fit's own chord pass will touch (it skips anything over 80 mm).
            ///     Split out because that skip is a plausible reason the fit reports "30 -> 2" while this measures 28:
            ///     a wide facet is exactly the shape that spans a concavity.
            /// </summary>
            public int ChordWide { get; set; }

            /// <summary>
            ///     Longest edge of the worst chord triangle, and the median across all of them. This is what separates
            ///     "the pass pushed the wrong way" from "the facet is too big to follow the body": a flat facet can
            ///     chase a cylinder only down to its own size, so a 150 mm triangle across a 100 mm arm reads as 30 mm
            ///     of chord however far its corners are pushed.
            /// </summary>
            public float ChordMedianEdgeMetres { get; set; }

            public float ChordMaxEdgeMetres { get; set; }

            public int InvertedTriangles { get; set; }
            public int Slivers { get; set; }
            public int StretchedEdges { get; set; }

            /// <summary>
            ///     The multiple of the median edge <see cref="StretchedEdges" /> was counted against - the limit the
            ///     gate actually used, so a Relaxed run reports the 8 it was judged by instead of a fixed 6.
            /// </summary>
            public float StretchFactor { get; set; }

            public float MedianEdgeMetres { get; set; }
            public float LongestEdgeMetres { get; set; }

            /// <summary>Longest edge of the mesh BEFORE the fit touched it, so growth can be told from anisotropy.</summary>
            public float ReferenceLongestEdgeMetres { get; set; }

            /// <summary>Longest edge now over longest edge before. 1.0 means the fit lengthened nothing.</summary>
            public float EdgeGrowth => ReferenceLongestEdgeMetres > 1e-5f
                ? LongestEdgeMetres / ReferenceLongestEdgeMetres
                : 1f;

            public int RimPositions { get; set; }
            public int RimSamples { get; set; }
            public int CoverageSamples { get; set; }
            public int CoveredSamples { get; set; }
            public int UncoveredSamples { get; set; }
            public int UncoveredBeyondGap { get; set; }
            public float WorstUncoveredGapMetres { get; set; }

            // WHY a judged body point was not covered. Without these the count is unarguable: "48 uncovered" could
            // mean a hole, or cloth that sank inside the body, and those are different fixes.
            public int RejectedBehind { get; set; }
            public int RejectedFacing { get; set; }

            /// <summary>
            ///     Where the uncovered body points are, so a report says WHICH region failed rather than only how many.
            ///     A count with no location is what made the old colour metric unarguable: "419 pixels" says nothing
            ///     about whether the shirt is missing at the armpit or at the waist.
            /// </summary>
            public Vector3 UncoveredBoundsMin { get; set; } = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);

            public Vector3 UncoveredBoundsMax { get; set; } = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            public Vector3 WorstUncoveredPoint { get; set; }

            public bool Acceptable { get; set; }

            /// <summary>One line per FAILED metric, with the number and the limit that rejected it.</summary>
            public List<string> Failures { get; } = new List<string>();

            public string Describe()
            {
                var text = new StringBuilder();
                text.AppendLine("acceptance: " + (Acceptable ? "PASS" : "FAIL") + "  verts=" + VertexCount +
                                " tris=" + TriangleCount);
                text.AppendLine("  penetration " + Penetrating + " (" + Percent(Penetrating, VertexCount) +
                                "), deepest " + Millimetres(MaxPenetrationMetres));
                text.AppendLine("  suspension  " + Suspended + " (" + Percent(Suspended, VertexCount) +
                                "), highest " + Millimetres(MaxSuspensionMetres));
                text.AppendLine("  chords      " + ChordTriangles + " (" + Percent(ChordTriangles, TriangleCount) + ")" +
                                (ChordTriangles == 0
                                    ? " - none"
                                    : ", " + ChordWide + " on wide facets, facet edge median " +
                                      Millimetres(ChordMedianEdgeMetres) + " max " + Millimetres(ChordMaxEdgeMetres) +
                                      ", deepest " + Millimetres(MaxChordDepthMetres) + " at " + Point(WorstChordPoint) +
                                      "  x " + Range(ChordBoundsMin.x, ChordBoundsMax.x) +
                                      ", y " + Range(ChordBoundsMin.y, ChordBoundsMax.y) +
                                      ", z " + Range(ChordBoundsMin.z, ChordBoundsMax.z)));
                text.AppendLine("  inverted    " + InvertedTriangles + " (" +
                                Percent(InvertedTriangles, TriangleCount) + "), slivers " + Slivers);
                text.AppendLine("  edges       median " + Millimetres(MedianEdgeMetres) + ", longest " +
                                Millimetres(LongestEdgeMetres) + " vs " +
                                Millimetres(ReferenceLongestEdgeMetres) + " before (x" +
                                EdgeGrowth.ToString("F2") + "), over " + StretchFactor.ToString("0.###") +
                                "x median: " + StretchedEdges);
                text.AppendLine("  coverage    " + CoveredSamples + "/" + CoverageSamples +
                                " body point(s) covered, " + UncoveredBeyondGap + " past the gap limit, widest " +
                                "opening " + Millimetres(WorstUncoveredGapMetres) + " (" + RimSamples +
                                " at a rim of " + RimPositions + ", not judged)");

                if (UncoveredSamples > 0)
                    text.AppendLine("  uncovered   " + UncoveredSamples + " = " + RejectedBehind + " behind the body + " +
                                    RejectedFacing + " facing the wrong way; x " +
                                    Range(UncoveredBoundsMin.x, UncoveredBoundsMax.x) +
                                    ", y " + Range(UncoveredBoundsMin.y, UncoveredBoundsMax.y) +
                                    ", z " + Range(UncoveredBoundsMin.z, UncoveredBoundsMax.z) +
                                    "  worst at " + Point(WorstUncoveredPoint));

                for (var i = 0; i < Failures.Count; i++) text.AppendLine("  FAILED " + Failures[i]);

                return text.ToString().TrimEnd();
            }

            private static string Percent(int count, int total) =>
                total <= 0 ? "-" : (100f * count / total).ToString("F2") + "%";

            private static string Millimetres(float metres) => (metres * 1000f).ToString("F1") + " mm";

            private static string Range(float min, float max) =>
                float.IsInfinity(min) || float.IsInfinity(max)
                    ? "(none)"
                    : min.ToString("F2") + ".." + max.ToString("F2");

            private static string Point(Vector3 point) =>
                "(" + point.x.ToString("F2") + ", " + point.y.ToString("F2") + ", " + point.z.ToString("F2") + ")";
        }
    }
}
#endif
