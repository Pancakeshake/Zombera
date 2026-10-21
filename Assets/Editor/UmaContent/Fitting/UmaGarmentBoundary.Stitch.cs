#if UNITY_EDITOR
// UmaGarmentBoundary.Stitch.cs
// Partial of UmaGarmentBoundary: closes a hole by JOINING its rim to nearby surface vertices instead of capping it with a
// fan.
//
// WHY. The Meshy export is perforated - measured on the source mesh: 33 boundary loops, of which only four are intended
// openings (hem 1.187 m, collar 0.566 m, two cuffs at 0.457 and 0.451 m). The other 29 are punctures between 2 mm and
// 97 mm round, scattered across the chest and back panels. The decimator removes most of them, but four survived to the
// 2,000-triangle mesh, and a fan CAP does not really repair a puncture: it adds a second surface over the first, which
// then has to be pushed clear of the body like any other cloth, and in a crease it folds.
//
// Joining is the repair that matches the defect. A puncture's rim is, by definition, next to the surface it was torn out
// of, so each rim vertex is moved onto the nearest vertex that is NOT part of the loop. The hole closes by the rim
// shrinking into the surrounding mesh rather than by a patch being laid over it, no triangles are added, and the
// triangles that collapse to zero area are dropped in the same pass.
//
// The cap matters: a rim vertex may only move about one edge length, so this cannot drag a panel across the body. If most
// of a loop has no target inside the cap, the loop is not a puncture - it is a real opening - and the caller falls back
// to its previous behaviour.
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    public static partial class UmaGarmentBoundary
    {
        /// <summary>
        ///     How far a rim vertex may travel to reach the surface it joins. One median edge length at the 2,000-triangle
        ///     budget is ~29 mm, so this is deliberately less than that: a stitch is a local repair, not a re-surface.
        /// </summary>
        private const float StitchCapMetres = 0.022f;

        /// <summary>Loops larger than this are treated as openings and never stitched, whatever they measure.</summary>
        private const float StitchMaxPerimeterMetres = 0.35f;

        /// <summary>Two positions closer than this are the same point, so a triangle using both has no area.</summary>
        private const float DegenerateMetres = 0.0002f;

        /// <summary>
        ///     Moves every rim position of <paramref name="loop" /> onto the nearest surface position within
        ///     <see cref="StitchCapMetres" />. Returns how many were moved; the caller decides whether that is enough to
        ///     call the hole closed.
        /// </summary>
        private static int Stitch(
            List<int> loop, Vector3[] centres, bool[] isRim, int groupCount, float perimeter)
        {
            if (perimeter > StitchMaxPerimeterMetres) return 0;

            var capSquared = StitchCapMetres * StitchCapMetres;
            var moved = 0;

            // Targets are computed against the ORIGINAL positions for every rim vertex before any of them move, so an
            // early stitch cannot become the target of a later one and chain a loop across the panel.
            var snapshot = (Vector3[])centres.Clone();

            for (var i = 0; i < loop.Count; i++)
            {
                var rim = loop[i];
                if (rim < 0 || rim >= groupCount) continue;

                var from = snapshot[rim];
                var best = -1;
                var bestSquared = capSquared;

                for (var g = 0; g < groupCount; g++)
                {
                    if (isRim[g]) continue;

                    var squared = (snapshot[g] - from).sqrMagnitude;
                    if (squared >= bestSquared) continue;

                    bestSquared = squared;
                    best = g;
                }

                if (best < 0) continue;

                centres[rim] = snapshot[best];
                moved++;
            }

            return moved;
        }

        /// <summary>
        ///     Mean distance from a loop's rim to the body surface. Separates an armpit gap (a couple of centimetres off the
        ///     torso) from a sleeve opening (a cuff, tens of millimetres off the arm).
        /// </summary>
        private static float LoopBodyDistance(List<int> loop, Vector3[] centres, UmaBodySurfaceQuery query)
        {
            if (query == null || loop == null || loop.Count == 0) return float.MaxValue;

            var total = 0f;
            var counted = 0;

            for (var i = 0; i < loop.Count; i++)
            {
                var group = loop[i];
                if (group < 0 || group >= centres.Length) continue;
                if (!query.TryClosest(centres[group], out var hit)) continue;

                total += hit.Distance;
                counted++;
            }

            return counted > 0 ? total / counted : float.MaxValue;
        }

        /// <summary>
        ///     Flags every triangle whose corners have collapsed onto each other, which is what a stitch (and a slit drawn
        ///     shut) leaves behind. They are removed rather than kept as zero-area faces: they still count as triangles in
        ///     any budget measurement and they show up as slivers in the acceptance report.
        /// </summary>
        private static void CollectDegenerate(Vector3[] centres, int[] groups, int[] triangles, List<int> drop)
        {
            var squared = DegenerateMetres * DegenerateMetres;

            for (var t = 0; t + 2 < triangles.Length; t += 3)
            {
                var a = groups[triangles[t]];
                var b = groups[triangles[t + 1]];
                var c = groups[triangles[t + 2]];

                if (a == b || b == c || a == c ||
                    (centres[a] - centres[b]).sqrMagnitude <= squared ||
                    (centres[b] - centres[c]).sqrMagnitude <= squared ||
                    (centres[c] - centres[a]).sqrMagnitude <= squared)
                {
                    drop.Add(t);
                }
            }
        }
    }
}
#endif
