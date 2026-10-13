#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The STACKING half of the kitchen planner: where each wall-mounted piece goes once the base run beneath
    ///     it has been decided.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THE HOOD WAS 185.8 mm OFF ITS HOB, AND THE CAUSE WAS THE MECHANISM, NOT THE ARITHMETIC. The base arm
    ///     and the wall arm were each chained from the same corner <c>Right</c>-onto-<c>Left</c> and then trusted
    ///     to line up. They cannot: a wall cupboard and the base cabinet under it are DIFFERENT WIDTHS, so even
    ///     when both arms start at exactly the same point, the nth wall piece has drifted from the nth base piece
    ///     by the sum of the differences ahead of it. Measured on the L-shaped kitchen: 185.8 mm, reported by the
    ///     build and explicitly left uncorrected — <c>artifacts/kitchen-one-family.txt</c>.
    ///     </para>
    ///     <para>
    ///     THE FIX IS TO STOP CHAINING THE WALL ARM INDEPENDENTLY. A wall piece that has to sit over a particular
    ///     base piece is SEATED ON THAT BASE PIECE's measured span, and the pieces either side of it follow from
    ///     it. That is what a joiner does: the hood is centred on the hob, and the cupboards run out from there.
    ///     </para>
    ///     <para>
    ///     THE HOOD IS NOT WIDER THAN A CABINET, WHICH IS WHY NO FILLER ALONE COULD HAVE FIXED THIS. Measured,
    ///     <c>KitchenExhaust03</c> is 0.7929 m of run and <c>KitchenExhaust05</c> is 0.6654, against a base
    ///     cabinet's 0.4207 — the hood spans nearly TWO cabinets. The residual below is a real gap that some
    ///     piece has to occupy, and because the pack ships no filler at all (119 prefabs, none of them a
    ///     filler, plinth or spacer) the planner REPORTS it rather than inventing geometry.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacer
    {
        /// <summary>
        ///     Tie-break for ordering: a wall piece whose aligned base piece starts EARLIER must be positioned
        ///     first. Ties break on index so the result is deterministic.
        /// </summary>
        private static int Precedes(int indexA, int baseA, int indexB, int baseB) =>
            baseA != baseB ? baseA.CompareTo(baseB) : indexA.CompareTo(indexB);

        /// <summary>One base-run piece with its measured span along the run.</summary>
        /// <remarks>
        ///     A base piece's span comes from the placement, which is measured — <c>MinAlongRun</c>/<c>MaxAlongRun</c>
        ///     rather than a nominal width — because a cabinet's pivot is not its centre and a nominal width would
        ///     reintroduce the pivot error this whole file exists to remove.
        /// </remarks>
        public readonly struct BaseSpan
        {
            /// <summary>Left (low-coordinate) edge along the run axis, in room-local coordinates.</summary>
            public readonly float From;

            /// <summary>Right (high-coordinate) edge along the run axis.</summary>
            public readonly float To;

            public float Width => To - From;
            public float Centre => (From + To) * 0.5f;

            public BaseSpan(float from, float to)
            {
                From = from;
                To = to;
            }
        }

        /// <summary>One wall-run piece once it has been seated over the base run.</summary>
        public readonly struct WallStackPiece
        {
            /// <summary>Index into the wall width array this was planned from.</summary>
            public readonly int Index;

            /// <summary>Left (low-coordinate) edge along the run axis — where the piece's leading edge lands.</summary>
            public readonly float Left;

            /// <summary>Width of the piece, as supplied.</summary>
            public readonly float Width;

            /// <summary>The base piece this one was seated on, or -1 when it simply follows its neighbour.</summary>
            public readonly int AlignedToBaseIndex;

            /// <summary>Clear space between the previous wall piece and this one; 0 for the first.</summary>
            public readonly float GapBefore;

            /// <summary>
            ///     True when this piece was seated on a base piece and its position is therefore fixed by the
            ///     alignment rather than by its neighbour. The pieces around it are cut to suit it.
            /// </summary>
            public readonly bool Locked;

            public float Right => Left + Width;

            internal WallStackPiece(int index, float left, float width, int alignedToBaseIndex, float gapBefore,
                bool locked)
            {
                Index = index;
                Left = left;
                Width = width;
                AlignedToBaseIndex = alignedToBaseIndex;
                GapBefore = gapBefore;
                Locked = locked;
            }
        }

        /// <summary>The wall run seated over its base run, with every residual reported.</summary>
        public readonly struct WallStack
        {
            /// <summary>Every wall piece, in run order from the low-coordinate end.</summary>
            public readonly List<WallStackPiece> Pieces;

            /// <summary>Low-coordinate end of the base run the wall pieces were seated against.</summary>
            public readonly float RunStart;

            /// <summary>High-coordinate end of the base run.</summary>
            public readonly float RunEnd;

            /// <summary>Left edge of the first wall piece.</summary>
            public readonly float WallFrom;

            /// <summary>Right edge of the last wall piece.</summary>
            public readonly float WallTo;

            /// <summary>
            ///     Space between the base run's start and the first wall piece. THIS IS THE FILLER. A positive value
            ///     means something has to stand there — a scribe panel, a filler strip, or a shorter first cupboard.
            /// </summary>
            public readonly float StartResidual;

            /// <summary>Space between the last wall piece and the base run's end. Same meaning at the other end.</summary>
            public readonly float EndResidual;

            /// <summary>Widest gap BETWEEN two wall pieces, which is also a filler's job.</summary>
            public readonly float WidestGap;

            /// <summary>
            ///     True when every aligned piece ended up exactly centred on its base piece. FALSE means the base
            ///     run was too short to hold the wall run with the alignment intact, so an appliance — a hood — is
            ///     off its hob and the run should be shortened or the appliance moved rather than built.
            /// </summary>
            /// <remarks>
            ///     THIS IS THE FIELD THAT STOPS A CLAMP FROM LYING. Sliding a run to make it fit and saying nothing
            ///     produces a layout whose numbers are all tidy and whose hood is in the wrong place.
            /// </remarks>
            public readonly bool AlignmentHonoured;

            /// <summary>
            ///     Index of the wall piece the layout was anchored on, or -1 when nothing was aligned. Exposed so a
            ///     caller can tell "this run has no appliance to align to" from "it has one and it did not take".
            /// </summary>
            public readonly int AnchorIndex;

            /// <summary>Diagnostic only: the run's left edge before the final slide, and the slide applied.</summary>
            public readonly float LaidFrom;

            /// <summary>Diagnostic only: see <see cref="LaidFrom"/>.</summary>
            public readonly float AppliedShift;

            /// <summary>Clear length of the base run.</summary>
            public float RunLength => RunEnd - RunStart;

            /// <summary>Total run covered by wall pieces.</summary>
            public float WallLength => WallTo - WallFrom;

            /// <summary>True when nothing needs filling — every wall piece butts its neighbour and the ends are flush.</summary>
            public bool IsFlush(float tolerance = 0.002f) =>
                StartResidual <= tolerance && EndResidual <= tolerance && WidestGap <= tolerance;

            /// <summary>
            ///     True when every wall piece sits inside the base run. A false here means an alignment could not
            ///     be honoured within the run's length — the hood was too far along for the cupboards beside it to
            ///     fit — and the caller should shorten the run or move the appliance rather than build it.
            /// </summary>
            public bool IsWithinRun(float tolerance = 1e-4f) =>
                WallFrom >= RunStart - tolerance && WallTo <= RunEnd + tolerance;

            internal WallStack(List<WallStackPiece> pieces, float runStart, float runEnd, float wallFrom,
                float wallTo, float startResidual, float endResidual, float widestGap, bool alignmentHonoured,
                int anchorIndex, float laidFrom = 0f, float appliedShift = 0f)
            {
                Pieces = pieces;
                RunStart = runStart;
                RunEnd = runEnd;
                WallFrom = wallFrom;
                WallTo = wallTo;
                StartResidual = startResidual;
                EndResidual = endResidual;
                WidestGap = widestGap;
                AlignmentHonoured = alignmentHonoured;
                AnchorIndex = anchorIndex;
                LaidFrom = laidFrom;
                AppliedShift = appliedShift;
            }
        }

        /// <summary>
        ///     Seats every wall piece over the base run, centring each aligned piece on its base piece and running
        ///     the rest out from there.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE ALIGNED PIECES ARE PLACED FIRST, not in run order, because a later aligned piece can be pushed
        ///     by an earlier unaligned one and an alignment is a hard requirement while a gap is not. Their
        ///     positions are computed one after another from the base run's start, each one pushed right only if
        ///     it would overlap the piece already placed ahead of it.
        ///     </para>
        ///     <para>
        ///     THAT ORDERING IS WHY THIS IS NOT A SINGLE LEFT-TO-RIGHT PASS. Seating the hood at the hob's centre
        ///     and then running cupboards out from it gives a different answer from walking the run placing each
        ///     piece after the last — and the first is the one a joiner builds, because the hood's position is
        ///     fixed by the hob and the cupboards are cut to suit.
        ///     </para>
        /// </remarks>
        /// <param name="baseSpans">Base pieces in run order, with their measured spans.</param>
        /// <param name="wallWidths">Wall pieces in run order, by width.</param>
        /// <param name="alignWallToBase">
        ///     <c>alignWallToBase[wallIndex]</c> is the base piece that wall piece must centre on, or -1. This is
        ///     the whole point of the file: it is what "the hood goes over the hob" is expressed as.
        /// </param>
        public static WallStack StackWallRun(
            IReadOnlyList<BaseSpan> baseSpans, IReadOnlyList<float> wallWidths, IReadOnlyList<int> alignWallToBase,
            float moduleGap)
        {
            var placed = new List<WallStackPiece>(wallWidths?.Count ?? 0);

            if (baseSpans == null || baseSpans.Count == 0 || wallWidths == null || wallWidths.Count == 0)
                return new WallStack(placed, 0f, 0f, 0f, 0f, 0f, 0f, 0f, true, -1);

            var alignmentHonoured = true;
            var anchorIndex = -1;
            var runStart = baseSpans[0].From;
            var runEnd = baseSpans[baseSpans.Count - 1].To;

            // Order the aligned pieces by the base piece they sit on, so each is placed against a neighbour that
            // is already down. Unaligned pieces are not in this list at all.
            var aligned = new List<int>(wallWidths.Count);
            for (var i = 0; i < wallWidths.Count; i++)
            {
                var target = alignWallToBase != null && i < alignWallToBase.Count ? alignWallToBase[i] : -1;
                if (target >= 0 && target < baseSpans.Count && wallWidths[i] > 0f)
                    aligned.Add(i);
            }

            aligned.Sort((a, b) => Precedes(a, alignWallToBase[a], b, alignWallToBase[b]));

            // THE ALIGNED PIECES ARE LAID OUT BY APPENDING OUTWARD FROM THE ANCHOR, which is what makes a
            // centring collision impossible rather than something to repair afterwards. An earlier version walked
            // the run forward from the start and then shifted everything to centre the anchor — but a shift moves
            // the anchor with it, so the alignment could never come out, and clamping the leading piece instead
            // pushed the hood to 286.10 mm off its hob: worse than the 186.1 mm this file exists to fix.
            var locked = new float[wallWidths.Count];
            var isLocked = new bool[wallWidths.Count];
            var alignedCount = aligned.Count;

            for (var k = 0; k < alignedCount; k++)
            {
                var wallIndex = aligned[k];
                var width = wallWidths[wallIndex];
                var target = baseSpans[alignWallToBase[wallIndex]];

                // Centred on the base piece's MEASURED centre. If a piece already placed ahead of it leaves no
                // room for that, it is pushed right and the caller is told the alignment was broken.
                var left = target.Centre - width * 0.5f;

                if (k > 0)
                {
                    var previous = aligned[k - 1];
                    var previousRight = locked[previous] + wallWidths[previous];
                    if (left < previousRight + moduleGap)
                    {
                        left = previousRight + moduleGap;
                        alignmentHonoured = false;
                    }
                }

                locked[wallIndex] = left;
                isLocked[wallIndex] = true;
            }

            // The first locked piece is the anchor; everything is laid out from it.
            anchorIndex = -1;
            for (var i = 0; i < wallWidths.Count && anchorIndex < 0; i++)
                if (isLocked[i])
                    anchorIndex = i;

            if (anchorIndex < 0)
            {
                // Nothing is aligned, so the wall run simply starts with the base run.
                var cursor = runStart;
                for (var i = 0; i < wallWidths.Count; i++)
                {
                    placed.Add(new WallStackPiece(i, cursor, wallWidths[i], -1, i == 0 ? 0f : moduleGap, false));
                    cursor += wallWidths[i] + moduleGap;
                }
            }
            else
            {
                // THE ANCHOR GOES DOWN FIRST, at exactly the position its base piece asks for. Every other piece
                // is then laid out AROUND it rather than the run being laid out and the anchor slid to fit: the
                // slide moves the anchor with it, which is how the hood ended up 286.10 mm off its hob — the
                // alignment broken by the very correction meant to make the run fit.
                placed.Add(new WallStackPiece(anchorIndex, locked[anchorIndex], wallWidths[anchorIndex],
                    alignWallToBase?[anchorIndex] ?? -1, 0f, true));

                // Backwards: each earlier piece's RIGHT edge sits a gap before the next one's left.
                var left = locked[anchorIndex];
                for (var i = anchorIndex - 1; i >= 0; i--)
                {
                    left -= wallWidths[i];
                    placed.Insert(0, new WallStackPiece(i, left, wallWidths[i], -1, 0f, false));
                    left -= moduleGap;
                }

                // Forwards: the locked pieces at their seated positions, the rest butted on.
                for (var i = anchorIndex + 1; i < wallWidths.Count; i++)
                {
                    var alignmentTarget = alignWallToBase != null && i < alignWallToBase.Count
                        ? alignWallToBase[i]
                        : -1;

                    if (isLocked[i])
                    {
                        placed.Add(new WallStackPiece(i, locked[i], wallWidths[i], alignmentTarget, 0f, true));
                        continue;
                    }

                    var previousRight = placed[placed.Count - 1].Right;
                    placed.Add(new WallStackPiece(i, previousRight + moduleGap, wallWidths[i], -1, moduleGap, false));
                }
            }

            // THE RUN IS THEN SLID TO SIT INSIDE THE BASE RUN, WHICH IS ONLY EVER A TIDY-UP. A uniform slide
            // cannot break an alignment — it moves the seated piece and its base piece's frame together — so if
            // the seated piece does not end up on its base piece's centre afterwards, the slide was not the
            // cause and the layout is reported as not honoured.
            var laidFrom = placed[0].Left;
            var laidTo = placed[placed.Count - 1].Right;
            var laidLength = laidTo - laidFrom;
            var appliedShift = 0f;

            if (laidLength <= runEnd - runStart)
            {
                var wanted = Mathf.Clamp(laidFrom, runStart, runEnd - laidLength);
                var shift = wanted - laidFrom;

                if (Mathf.Abs(shift) > 1e-6f)
                {
                    appliedShift = shift;
                    for (var i = 0; i < placed.Count; i++)
                        placed[i] = new WallStackPiece(placed[i].Index, placed[i].Left + shift, placed[i].Width,
                            placed[i].AlignedToBaseIndex, placed[i].GapBefore, placed[i].Locked);
                }
            }
            else
            {
                // The wall run is longer than the base run it sits on: no position can hold it.
                alignmentHonoured = false;
            }

            // Verify the alignment from the FINAL positions rather than trusting the branch that produced them.
            if (anchorIndex >= 0 && alignWallToBase != null)
            {
                var seated = placed.Find(p => p.Index == anchorIndex);
                var expected = baseSpans[alignWallToBase[anchorIndex]].Centre;
                var actual = seated.Left + seated.Width * 0.5f;

                if (Mathf.Abs(actual - expected) > 1e-3f)
                    alignmentHonoured = false;
            }

            // GapBefore IS DERIVED FROM THE FINAL POSITIONS, not from the branch that happened to place the
            // piece. The forward walk knows a gap was applied, but a piece placed BACKWARDS from the anchor, or
            // seated on its base piece, does not — so half the field was 0 while real 100 mm gaps sat between the
            // pieces. A reported gap that disagrees with the geometry beside it is worse than no gap at all.
            for (var i = 1; i < placed.Count; i++)
            {
                var gap = Mathf.Max(0f, placed[i].Left - placed[i - 1].Right);
                placed[i] = new WallStackPiece(placed[i].Index, placed[i].Left, placed[i].Width,
                    placed[i].AlignedToBaseIndex, gap, placed[i].Locked);
            }

            var wallFrom = placed[0].Left;
            var wallTo = placed[placed.Count - 1].Right;
            var widestGap = 0f;
            for (var i = 1; i < placed.Count; i++)
                widestGap = Mathf.Max(widestGap, placed[i].Left - placed[i - 1].Right);

            return new WallStack(placed, runStart, runEnd, wallFrom, wallTo,
                Mathf.Max(0f, wallFrom - runStart), Mathf.Max(0f, runEnd - wallTo), widestGap, alignmentHonoured,
                anchorIndex, laidFrom, appliedShift);
        }

        /// <summary>
        ///     Builds the alignment map for a wall run from a list of (wall piece centres on a base piece) pairs.
        /// </summary>
        /// <remarks>
        ///     A convenience so a caller does not hand-build an array of -1s, which is easy to get off by one and
        ///     silently centres the wrong cupboard over the wrong appliance.
        /// </remarks>
        public static int[] AlignWallToBase(int wallCount, params (int wallIndex, int baseIndex)[] pairs)
        {
            var map = new int[wallCount];
            for (var i = 0; i < wallCount; i++)
                map[i] = -1;

            if (pairs == null)
                return map;

            for (var i = 0; i < pairs.Length; i++)
            {
                var (wallIndex, baseIndex) = pairs[i];
                if (wallIndex >= 0 && wallIndex < wallCount)
                    map[wallIndex] = baseIndex;
            }

            return map;
        }
    }
}
#endif
