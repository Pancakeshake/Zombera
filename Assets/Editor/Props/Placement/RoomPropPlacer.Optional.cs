#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     The OPTIONAL half of the room placer: filling whatever run the required fixtures leave, without
    ///     crowding the entrance and without drawing wall clutter across a window.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     Split out of <c>RoomPropPlacer.cs</c> because that file passed 650 lines, and because this is a
    ///     genuinely separate decision: the required set is chosen ONCE for the whole room and must all fit
    ///     or the room is refused, while optional props are placed one at a time into whatever is left and
    ///     may be declined freely.
    ///     </para>
    ///     <para>
    ///     Shares the placer's role as a partial so it can reuse <c>BuildPlacement</c>, <c>OverlapsWindow</c>
    ///     and the module-picking rules. A second copy of the seating geometry is exactly how a wall-backed
    ///     prop ends up flush in one path and buried in the other.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacer
    {
        /// <summary>
        ///     Fills the leftover run with the optional roles.
        /// </summary>
        /// <param name="cursor">
        ///     The far edge of the required set along the run, which is where the free space begins.
        /// </param>
        /// <remarks>
        ///     <para>
        ///     THE FREE SPACE IS SEARCHED, not assumed to be one strip. The required set splits a wall's run
        ///     into up to two stretches, and a WINDOW splits it further, so a single cursor only ever finds
        ///     one of them. Measured: with a window at the middle of a 6 m wall the cursor landed on the
        ///     window's keep-clear zone and every accessory was declined, even though a 1.2 m stretch at the
        ///     end of the same wall was free — the room came out with a bare wall it had space to dress.
        ///     </para>
        ///     <para>
        ///     Each interval is walked from the end the required fixtures are NOT on, so clutter stays
        ///     grouped with the furniture rather than meeting the room's entrance.
        ///     </para>
        /// </remarks>
        private static void AddOptional(
            in RoomPlacementRequest request,
            in WallRun run,
            List<RoomPropPlacement> placed,
            float cursor,
            bool anchorAtStart,
            IReadOnlyList<RoomPropModule> catalog,
            IReadOnlyList<RoomPropRole> optionalRoles,
            int limit = -1)
        {
            if (run.Length <= 0f || optionalRoles == null || optionalRoles.Count == 0)
                return;

            // THE ROOM'S BUDGET IS A CEILING ON EVERY PHASE, and this pass was the one that did not check it.
            // `PropBudget` is documented as "counted after every phase" and the fill, the named pieces and the
            // spread all stop at it — but the optional pass takes the room's whole accessory allowance without
            // looking, so it could seat the piece that put a room one over. Measured: a 2.9 x 9.0 m hallway came out
            // with 4 props against a budget of 3.
            if (request.PropBudget > 0 && placed.Count >= request.PropBudget)
                return;

            // A LIMIT OF ITS OWN, so the SAME roles can be offered to every wall a few at a time. The primary
            // wall takes the room's whole accessory allowance; each of the others takes one piece, which is what
            // spreads cupboards around a room instead of stacking them against the first wall chosen.
            var cap = limit >= 0 ? limit : request.MaxAccessories;
            if (cap <= 0)
                return;

            // The required set runs from the run's start when it was anchored there, and ends at the cursor;
            // otherwise it ends at the run's end and begins at the cursor.
            var blockedFrom = anchorAtStart ? float.NaN : cursor;
            var blockedTo = anchorAtStart ? cursor : float.NaN;

            var intervals = CollectFreeIntervals(run, blockedFrom, blockedTo, request.EndInset);
            if (intervals.Count == 0)
                return;

            var seated = new List<RoomPropPlacement>(2);
            var made = 0;

            for (var r = 0; r < optionalRoles.Count && made < cap; r++)
            {
                var role = optionalRoles[r];
                var candidates = CollectRole(catalog, role);

                // Largest first within the role, so a full towel rail is preferred over a small holder.
                // SelectCandidate relies on this order, so the comparable-size scan can stop early.
                candidates.Sort((a, b) => b.Run.CompareTo(a.Run));

                for (var i = 0; i < intervals.Count && made < cap; i++)
                {
                    if (!TrySeatInInterval(
                            request, run, intervals[i], candidates, role, Salt(r, i),
                            blockedFrom, blockedTo, out var placement))
                        continue;

                    // FITTING THE RUN IS NOT THE SAME AS FITTING THE ROOM. The interval was cut out of the
                    // required set ON THIS WALL, so it says nothing about a fixture standing on a PERPENDICULAR
                    // wall whose footprint reaches into this corner. Measured before this check existed: a
                    // 1.91 x 2.27 m bed and a 2.57 x 0.89 m wardrobe sharing 2.24 x 0.86 m of floor — the
                    // wardrobe standing inside the bed — on a room whose every joint was otherwise clean.
                    var module = ModuleOf(catalog, placement);

                    if (module.IsValid &&
                        ClashesWithAny(request, FootprintOf(placement, module), placed, catalog))
                        continue;

                    seated.Add(placement);
                    made++;
                }
            }

            // Sorted by position before being handed back, so the output order does not depend on which end
            // of the wall happened to be searched first. The key is precomputed because `run` is an `in`
            // parameter and cannot be captured by a comparison delegate.
            var keys = new float[seated.Count];
            for (var i = 0; i < seated.Count; i++)
                keys[i] = run.AlongAxis(new Vector2(seated[i].Pivot.x, seated[i].Pivot.z));

            for (var i = 1; i < seated.Count; i++)
            {
                var placement = seated[i];
                var key = keys[i];
                var j = i - 1;

                while (j >= 0 && keys[j] > key)
                {
                    seated[j + 1] = seated[j];
                    keys[j + 1] = keys[j];
                    j--;
                }

                seated[j + 1] = placement;
                keys[j + 1] = key;
            }

            placed.AddRange(seated);
        }

        /// <summary>
        ///     The stretches of a wall's run that the required fixtures do not occupy, longest first.
        /// </summary>
        /// <param name="blockedFrom">
        ///     Along-run coordinate where the required set begins, or NaN when it was anchored at the run's
        ///     start.
        /// </param>
        /// <param name="blockedTo">Along-run coordinate where the required set ends, or NaN.</param>
        private static List<Interval> CollectFreeIntervals(
            in WallRun run, float blockedFrom, float blockedTo, float endInset)
        {
            // The full usable run as one interval, before the required set is subtracted from it.
            var work = new List<Interval>(3)
            {
                new(run.RunStart + endInset, run.RunEnd - endInset),
            };

            if (!float.IsNaN(blockedFrom))
                work = Subtract(work, blockedFrom, run.RunEnd);
            else if (!float.IsNaN(blockedTo))
                work = Subtract(work, run.RunStart, blockedTo);

            work.Sort((a, b) => b.Length.CompareTo(a.Length));
            return work;
        }

        /// <summary>Removes the span <c>[from, to]</c> from every interval in the list.</summary>
        private static List<Interval> Subtract(List<Interval> intervals, float from, float to)
        {
            var result = new List<Interval>(intervals.Count + 1);

            for (var i = 0; i < intervals.Count; i++)
            {
                var span = intervals[i];

                // No overlap: the span survives whole.
                if (span.To <= from || span.From >= to)
                {
                    result.Add(span);
                    continue;
                }

                if (span.From < from)
                    result.Add(new Interval(span.From, from));

                if (span.To > to)
                    result.Add(new Interval(to, span.To));
            }

            return result;
        }

        /// <summary>
        ///     Seats a candidate that fits inside one interval, clear of every window, RANDOMISED among pieces
        ///     of comparable size.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     THE LARGEST THAT FITS IS STILL PREFERRED, but no longer exclusively. Taking the first fit made
        ///     this choice deterministic, so every room of a size got the same towel rail and the same holder —
        ///     the same "stamped row of houses" problem the required fixtures had. Only pieces within
        ///     <see cref="PieceChoiceTolerance"/> of the largest that fits are candidates, so the seed varies
        ///     WHICH rail you get without varying WHETHER the wall is dressable at all.
        ///     </para>
        ///     <para>
        ///     The FIRST candidate that fits rather than the largest overall: a 0.84 m rail will not fit a
        ///     0.46 m stretch, but the 0.29 m holder beside it will, and declining the role outright because
        ///     its largest module was too big is how a dressable wall ends up bare.
        ///     </para>
        /// </remarks>
        /// <param name="requiredFrom">
        ///     Along-run coordinate where the required set begins, or NaN. Used only to decide which end of
        ///     the interval clutter should grow from, so it stays grouped with the furniture.
        /// </param>
        /// <param name="salt">
        ///     Distinguishes this interval from the others in the same room, so two free stretches on one wall
        ///     do not always receive the same piece.
        /// </param>
        private static bool TrySeatInInterval(
            in RoomPlacementRequest request,
            in WallRun run,
            in Interval interval,
            List<RoomPropModule> candidates,
            RoomPropRole role,
            int salt,
            float requiredFrom,
            float requiredTo,
            out RoomPropPlacement placement)
        {
            placement = default;

            if (interval.Length <= 0f)
                return false;

            // Grown away from the required set: when the set is on the interval's LOW side, clutter starts
            // at the interval's high end, and the other way round.
            var fromFarEnd = !float.IsNaN(requiredFrom) && requiredFrom <= interval.From;

            // Every extent is read on the axis the wall run rotates the module onto.
            var alongX = run.RunsAlongX;
            var windowAcrossInterval =
                OverlapsWindow(run, interval.From, interval.To, request.Windows, request.WindowBand);

            var choice = SelectCandidate(request, run, interval, candidates, fromFarEnd,
                alongX, windowAcrossInterval, salt);
            if (!choice.Found)
                return false;

            placement = BuildPlacement(request, choice.Module, role, run, choice.PivotAlongRun);
            return true;
        }

        /// <summary>One seatable piece and the along-run pivot it takes, or <c>Found = false</c>.</summary>
        private readonly struct Slot
        {
            internal readonly bool Found;
            internal readonly RoomPropModule Module;
            internal readonly float PivotAlongRun;

            internal Slot(bool found, RoomPropModule module, float pivotAlongRun)
            {
                Found = found;
                Module = module;
                PivotAlongRun = pivotAlongRun;
            }
        }

        /// <summary>
        ///     Picks which of the fitting candidates to seat: the largest that fits, then the seed among the
        ///     pieces within <see cref="PieceChoiceTolerance"/> of it.
        /// </summary>
        private static Slot SelectCandidate(
            in RoomPlacementRequest request,
            in WallRun run,
            in Interval interval,
            List<RoomPropModule> candidates,
            bool fromFarEnd,
            bool alongX,
            bool windowAcrossInterval,
            int salt)
        {
            // Pass 1: how many of the LEADING candidates are equally good. The list is sorted largest-first,
            // so the comparable ones are a prefix and the scan can stop at the first that is too small.
            var comparable = 0;
            var largest = -1f;
            float wantPivot = 0f;

            for (var i = 0; i < candidates.Count; i++)
            {
                if (!TryResolveSlot(request, run, interval, candidates[i], fromFarEnd, alongX,
                        windowAcrossInterval, out var pivot))
                    continue;

                var footprint = candidates[i].FootprintOn(alongX);
                if (largest < 0f)
                {
                    largest = footprint;
                    wantPivot = pivot;
                }
                else if (footprint < largest - PieceChoiceTolerance)
                {
                    break;
                }

                comparable++;
            }

            if (comparable == 0)
                return default;

            // Pass 2: take the chosen one.
            var want = PickIndex(request.Seed, salt, comparable);
            for (var i = 0; i < candidates.Count; i++)
            {
                if (!TryResolveSlot(request, run, interval, candidates[i], fromFarEnd, alongX,
                        windowAcrossInterval, out var pivot))
                    continue;

                if (candidates[i].FootprintOn(alongX) < largest - PieceChoiceTolerance)
                    break;

                if (want-- == 0)
                    return new Slot(true, candidates[i], pivot);
            }

            // Unreachable while both passes agree, and a fallback rather than a thrown exception because a
            // diagnostic run is not worth failing over a prop that would simply land where it first fitted.
            return new Slot(true, candidates[0], wantPivot);
        }

        /// <summary>
        ///     Where one candidate would sit if it were seated here, accounting for a window that covers only
        ///     PART of the interval: the same piece is then retried at the interval's other end.
        /// </summary>
        private static bool TryResolveSlot(
            in RoomPlacementRequest request,
            in WallRun run,
            in Interval interval,
            RoomPropModule module,
            bool fromFarEnd,
            bool alongX,
            bool windowAcrossInterval,
            out float pivotAlongRun)
        {
            pivotAlongRun = 0f;

            // The module's measured footprint along the run, which is what has to fit.
            var footprint = module.FootprintOn(alongX);
            if (footprint > interval.Length)
                return false;

            // The slab's LOW edge on the run's axis.
            var slabLow = fromFarEnd ? interval.To - footprint : interval.From;

            // The window test is against the GEOMETRY, not the pivot.
            var blocked = module.IsWallMounted &&
                          OverlapsWindow(run, slabLow, slabLow + footprint,
                              request.Windows, request.WindowBand);

            if (blocked)
            {
                if (!windowAcrossInterval)
                    return false;

                var altLow = fromFarEnd ? interval.From : interval.To - footprint;
                if (OverlapsWindow(run, altLow, altLow + footprint, request.Windows, request.WindowBand))
                    return false;

                slabLow = altLow;
            }

            pivotAlongRun = slabLow - SeatedRunMin(module, run);
            return true;
        }

        /// <summary>
        ///     A per-role, per-interval salt, so two free stretches on one wall do not always receive the same
        ///     piece and two roles do not move together.
        /// </summary>
        private static int Salt(int roleIndex, int intervalIndex) => 200 + roleIndex * 17 + intervalIndex;

        /// <summary>A stretch of a wall's run, used while working out where optional props can go.</summary>
        private readonly struct Interval
        {
            internal readonly float From;
            internal readonly float To;

            internal Interval(float from, float to)
            {
                From = from;
                To = to;
            }

            internal float Length => To - From;
        }
    }
}
#endif
