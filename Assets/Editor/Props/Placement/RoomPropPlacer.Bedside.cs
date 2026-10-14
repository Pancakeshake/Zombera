#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace Zombera.Editor
{
    /// <summary>
    ///     Where the bed goes, and the pair of bedside pieces that flank it.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///     THIS PHASE OWNS THE BED'S POSITION, not just the tables beside it. The required set lays its pieces out
    ///     from one end of a wall, which is right for a bath and wrong for a bed: measured, the bed started hard
    ///     against the wall's end EVERY time, so one side was always a corner with no room for a table, and the
    ///     bed was free to sit across a doorway because the only thing keeping it off one was the doorway's own
    ///     0.7 m keep-clear band.
    ///     </para>
    ///     <para>
    ///     SO THE BED IS MOVED TO A POSITION THAT WORKS, chosen by searching the wall rather than by nudging it a
    ///     fixed distance and hoping. A position is good when it clears every doorway by
    ///     <see cref="BedDoorClearance" /> AND leaves room for a table on each side; a position with one edge
    ///     against the wall is next best, because a bed in a corner legitimately has one table; and a position
    ///     that sits within the door clearance is not considered at all while any other position exists.
    ///     </para>
    ///     <para>
    ///     THE TABLES TOUCH THE BED. <see cref="BedsideGap" /> is 20 mm rather than the room's 100 mm module gap:
    ///     a bedside table is furniture that belongs to the bed, and a tenth of a metre of floor between them
    ///     reads as a piece that fell over rather than as a pair.
    ///     </para>
    /// </remarks>
    public static partial class RoomPropPlacer
    {
        /// <summary>Salt base for the bedside draws, kept clear of the other phases.</summary>
        private const int BedsideSalt = 6101;

        /// <summary>Slack on the fit test, in metres, so an exactly-equal gap is not decided by rounding.</summary>
        private const float FitSlack = 0.001f;

        /// <summary>How far a table stands off the bed it belongs to, in metres.</summary>
        private const float BedsideGap = 0.02f;

        /// <summary>
        ///     How far a bed must be from any doorway, in metres.
        /// </summary>
        /// <remarks>
        ///     A BED IS 2.3 m LONG AND CANNOT BE STEPPED OVER. The room's own keep-clear band is 0.7 m, which is
        ///     enough to stop a piece standing IN an opening and not enough to stop one walling it off — and a
        ///     bed beside a door takes the door out of use. 1.5 m is roughly the swing of a door plus a person
        ///     walking through it.
        /// </remarks>
        private const float BedDoorClearance = 1.5f;

        /// <summary>How coarsely the wall is swept for a position, in metres.</summary>
        private const float SeatStep = 0.05f;

        /// <summary>
        ///     Extra room a side must have before it counts as able to take a table, in metres.
        /// </summary>
        /// <remarks>
        ///     THE SEAT IS CHOSEN BY ARITHMETIC AND THE TABLE IS THEN PLACED BY TESTING, so a side that fits by a
        ///     millimetre is a side the sweep counts and the seating pass can still decline — the candidate list
        ///     may offer only a wider piece, or the piece may clash with a fixture already down. Measured as a bed
        ///     logged "(2 side(s) fit)" that then placed one piece. A centimetre costs nothing on a 5.8 m wall and
        ///     is what makes the count mean what it says.
        /// </remarks>
        private const float ShiftMargin = 0.01f;

        /// <summary>
        ///     Moves the bed to a usable position on its wall and stands a piece against each side of it.
        /// </summary>
        private static void AddBedside(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            List<RoomPropPlacement> into)
        {
            if (!request.HasBedside || into == null || into.Count == 0)
                return;

            var anchorIndex = FindAnchor(request, into);
            if (anchorIndex < 0)
                return;

            var anchorModule = ModuleOf(catalog, into[anchorIndex]);
            if (!anchorModule.IsValid)
                return;

            var candidates = BedsideCandidates(request, catalog);
            if (candidates.Count == 0)
                return;

            var runs = BuildWallRuns(request.Interior);
            var home = HostWallOf(anchorModule, runs, into[anchorIndex]);
            if (home.Id < 0)
                return;

            // ── FIND THE BEST WALL, AND THE BEST POSITION ON IT ───────────────────────────────────────────────
            var spot = BestBedSpot(request, catalog, runs, home, candidates, into, anchorIndex);

            if (!spot.Found)
            {
                Debug.LogWarning($"[PropPlacement] {request.Label}: no wall carries a bed clear of a doorway by " +
                                 $"{BedDoorClearance:F1} m — the bed is left where the required set put it.");
                return;
            }

            var host = spot.Wall;
            var seat = spot.Seat;
            var bedLength = anchorModule.FootprintOn(host.RunsAlongX);

            var bed = seat.Placement;
            bed = ShiftTo(bed, host, seat.LowEdge - CurrentLowEdge(bed, host, anchorModule));

            into[anchorIndex] = bed;

            // ── AND THE PAIR ──────────────────────────────────────────────────────────────────────────────────
            var placed = 0;
            placed += TrySeatBedside(request, catalog, candidates, host, seat.LowEdge, true, into, BedsideSalt);
            placed += TrySeatBedside(request, catalog, candidates, host, seat.LowEdge + bedLength, false, into,
                BedsideSalt + 7);

            Debug.Log($"[PropPlacement] {request.Label}: bed moved to {seat.LowEdge:F2}.." +
                      $"{seat.LowEdge + bedLength:F2} on wall {host.Id} " +
                      $"({seat.Tables} side(s) fit, door clearance {seat.DoorGap:F2} m), " +
                      $"{placed} bedside piece(s) placed.");
        }

        /// <summary>A position on a wall, and how good it is.</summary>
        private readonly struct Seat
        {
            internal readonly bool Found;
            internal readonly float LowEdge;
            internal readonly int Tables;
            internal readonly float DoorGap;
            internal readonly RoomPropPlacement Placement;

            internal Seat(bool found, float lowEdge, int tables, float doorGap, in RoomPropPlacement placement)
            {
                Found = found;
                LowEdge = lowEdge;
                Tables = tables;
                DoorGap = doorGap;
                Placement = placement;
            }
        }

        /// <summary>
        ///     The best WALL for the bed, and the best position on it.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     A BED IS NOT LIKE THE OTHER FIXTURES: it is 1.8-2.3 m long and it wants a table either side. Seating
        ///     it on whatever wall the required set happened to pick and then searching only that wall leaves the
        ///     room's other walls unconsidered — including the short end wall that holds a bed perfectly well.
        ///     Measured: three of sixteen main bedrooms came out with no bedside piece at all, every one of them on
        ///     a wall that could carry the bed but not the bed and a table.
        ///     </para>
        ///     <para>
        ///     THE SCORE IS THE ONE A SINGLE WALL ALREADY GETS, applied across all of them: more tables first, then
        ///     more door clearance. The bed's OWN wall is tested first and a tie keeps the incumbent, so a bed that
        ///     is already in the best place is not moved for nothing.
        ///     </para>
        ///     <para>
        ///     A WALL WITH NO POSITION AT ALL IS SKIPPED RATHER THAN FAILING THE ROOM. The bed fitting nowhere
        ///     clear of a doorway is the only true refusal, and it is reported once, by the caller.
        ///     </para>
        /// </remarks>
        private static BedSpot BestBedSpot(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            List<WallRun> runs,
            in WallRun home,
            List<RoomPropModule> candidates,
            List<RoomPropPlacement> into,
            int anchorIndex)
        {
            var module = ModuleOf(catalog, into[anchorIndex]);

            // The narrowest piece that could stand beside the bed, which is what a side must find room for. The
            // footprint reads the same on either axis — see `RoomPropModule.FootprintOn`.
            var narrowest = float.MaxValue;
            for (var i = 0; i < candidates.Count; i++)
                narrowest = Mathf.Min(narrowest, candidates[i].FootprintOn(true));

            var best = default(BedSpot);
            var bestTables = -1;
            var seen = 0;

            // ONE EXTRA STEP BEFORE THE LIST, carrying the bed's own wall, so it is tested first and stands as the
            // incumbent every other wall has to beat. Its own entry in the list is then skipped rather than
            // weighed a second time, which would bias the draw toward the wall the required set happened to pick.
            for (var i = -1; i < runs.Count; i++)
            {
                var run = i < 0 ? home : runs[i];

                if (i >= 0 && run.Id == home.Id)
                    continue;

                // The same reservation every other phase obeys: a reserved wall keeps its doorway clear.
                if (IsWallReserved(request.BlockedWalls, run.Id))
                    continue;

                var bedLength = module.FootprintOn(run.RunsAlongX);
                if (bedLength <= 0f)
                    continue;

                var seat = BestSeat(request, catalog, run, bedLength, narrowest, into, anchorIndex, BedsideSalt);
                if (!seat.Found)
                    continue;

                if (seat.Tables > bestTables)
                {
                    best = new BedSpot(run, seat);
                    bestTables = seat.Tables;
                    seen = 1;
                    continue;
                }

                if (seat.Tables < bestTables)
                    continue;

                // A WALL THAT CAN DO AS WELL IS AS GOOD A PLACE FOR THE BED, so it is drawn for rather than
                // ranked: otherwise a room's bed is always on whichever wall the sweep reached first.
                seen++;
                if (Mix(request.Seed, BedsideSalt + 31 + seen) % seen != 0)
                    continue;

                best = new BedSpot(run, seat);
            }

            return best;
        }

        /// <summary>A place for the bed: which wall, and where along it.</summary>
        private readonly struct BedSpot
        {
            internal readonly bool Found;
            internal readonly WallRun Wall;
            internal readonly Seat Seat;

            internal BedSpot(in WallRun wall, in Seat seat)
            {
                Found = true;
                Wall = wall;
                Seat = seat;
            }
        }

        /// <summary>
        ///     The best position for the bed along one wall: the most tables, then a SEEDED DRAW among the
        ///     positions that reach that count.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///     SWEPT RATHER THAN SOLVED, because what makes a position good is not smooth — the table count steps
        ///     at the point the second side gains room, and the door gap steps at the doorway's edge — so the best
        ///     position is at an edge of one of those steps and a sweep finds it. At 50 mm over a 9 m wall that is
        ///     180 cheap tests.
        ///     </para>
        ///     <para>
        ///     THE DRAW IS WHAT PUTS THE BED IN MORE THAN TWO PLACES. Breaking ties on door clearance instead
        ///     makes the best position a single peak, so every seed of a room with a given shape found the SAME
        ///     peak and the bed landed in one or two spots across a whole building — the user's report, and
        ///     correct. Door clearance is a FLOOR here, not a score: every position that survives the test above
        ///     already clears a doorway by <see cref="BedDoorClearance" />, so drawing among them cannot pick a
        ///     worse spot, only a different one. Reservoir sampling does it in one pass with no list.
        ///     </para>
        /// </remarks>
        private static Seat BestSeat(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            in WallRun host,
            float bedLength,
            float narrowest,
            List<RoomPropPlacement> into,
            int anchorIndex,
            int salt)
        {
            var low = host.RunStart + request.EndInset;
            var high = host.RunEnd - request.EndInset - bedLength;
            if (high < low)
                return default;

            var rest = OtherThan(into, anchorIndex);
            var module = ModuleOf(catalog, into[anchorIndex]);

            var best = default(Seat);
            var bestTables = -1;
            var seen = 0;

            for (var edge = low; edge <= high + 0.0001f; edge += SeatStep)
            {
                var candidate = BuildPlacement(request, module, module.Role, host,
                    edge - SeatedRunMin(module, host));

                if (OverlapsWindow(host, edge, edge + bedLength, request.Windows, request.WindowBand))
                    continue;

                if (ClashesWithAny(request, FootprintOf(candidate, module), rest, catalog))
                    continue;

                var rect = FootprintOf(candidate, module);
                var doorGap = DoorGap(rect, request.Doorways);

                // A POSITION INSIDE THE CLEARANCE IS NOT A CANDIDATE while any other is: it is the one thing the
                // bed must not do. Everything past this line is safe on that count, which is what makes the draw
                // below a free choice.
                if (doorGap < BedDoorClearance - 0.001f)
                    continue;

                var tables = TablesBeside(request, host, edge, bedLength, narrowest);

                if (tables > bestTables)
                {
                    best = new Seat(true, edge, tables, doorGap, candidate);
                    bestTables = tables;
                    seen = 1;
                    continue;
                }

                // A WORSE COUNT IS DROPPED, not drawn against: two tables is the arrangement being asked for and
                // a bed in a corner gets one, which is the stated exception.
                if (tables < bestTables)
                    continue;

                // EQUALLY GOOD, so it replaces the incumbent with probability 1/(seen+1) — uniform over every
                // position reaching this table count, one pass, no allocation.
                seen++;
                if (Mix(request.Seed, salt + seen) % seen != 0)
                    continue;

                best = new Seat(true, edge, tables, doorGap, candidate);
            }

            return best;
        }

        /// <summary>How many sides of a bed at this position can actually take a piece.</summary>
        /// <remarks>
        ///     <para>
        ///     IT HAS TO AGREE WITH <see cref="TrySeatBedside" />, which is what actually places the piece. Counting
        ///     a side that merely has LENGTH and then refusing it is how a bed came out with no bedside piece at
        ///     all: the seat was scored on a side that was 0.26 m of wall, and that 0.26 m was the far side of a
        ///     doorway the seating pass will not stand anything in.
        ///     </para>
        ///     <para>
        ///     THE MARGIN IS PART OF THE TEST, not a fudge on it: the caller then PLACES the piece, and a side that
        ///     fits by a millimetre is one the seating pass may still decline. See <see cref="ShiftMargin" />.
        ///     </para>
        /// </remarks>
        private static int TablesBeside(
            in RoomPlacementRequest request, in WallRun host, float lowEdge, float bedLength, float narrowest)
        {
            var need = narrowest + ShiftMargin - FitSlack;
            var limitLow = host.RunStart + request.EndInset;
            var limitHigh = host.RunEnd - request.EndInset;
            var tables = 0;

            if (SideTakesPiece(request, host, limitLow, lowEdge - BedsideGap, need))
                tables++;

            if (SideTakesPiece(request, host, lowEdge + bedLength + BedsideGap, limitHigh, need))
                tables++;

            return tables;
        }

        /// <summary>True when a stretch beside the bed is wide enough for a piece and clear of any doorway.</summary>
        private static bool SideTakesPiece(
            in RoomPlacementRequest request, in WallRun host, float low, float high, float need)
        {
            if (high - low < need)
                return false;

            if (TryGetDoorInterval(host, request.Doorways, request.DoorBand, out var doorFrom, out var doorTo) &&
                doorFrom < high && doorTo > low)
                return false;

            return true;
        }

        /// <summary>The distance from a footprint to the nearest doorway anywhere in the room.</summary>
        private static float DoorGap(in Rect rect, IReadOnlyList<RoomDoorway> doorways)
        {
            var nearest = float.MaxValue;

            if (doorways == null)
                return nearest;

            for (var i = 0; i < doorways.Count; i++)
            {
                var door = doorways[i].Position;

                // TO THE FOOTPRINT, not to its centre: a 2.3 m bed whose middle is 1.5 m from a door may still
                // have its corner across the opening.
                var dx = Mathf.Max(rect.xMin - door.x, door.x - rect.xMax, 0f);
                var dy = Mathf.Max(rect.yMin - door.y, door.y - rect.yMax, 0f);
                var gap = Mathf.Sqrt(dx * dx + dy * dy);

                if (gap < nearest)
                    nearest = gap;
            }

            return nearest;
        }

        /// <summary>The placed piece the bedside pair flanks, or -1 when the room has none.</summary>
        private static int FindAnchor(in RoomPlacementRequest request, List<RoomPropPlacement> placed)
        {
            for (var i = 0; i < placed.Count; i++)
                if (placed[i].Prefab != null &&
                    placed[i].Prefab.StartsWith(request.BedsideAnchorPrefix, System.StringComparison.Ordinal))
                    return i;

            return -1;
        }

        /// <summary>The modules that may be stood beside the anchor, smallest first.</summary>
        private static List<RoomPropModule> BedsideCandidates(
            in RoomPlacementRequest request, IReadOnlyList<RoomPropModule> catalog)
        {
            var found = new List<RoomPropModule>(8);

            for (var i = 0; i < catalog.Count; i++)
            {
                var module = catalog[i];
                if (!module.IsValid || module.Role != request.BedsideRole || module.Prefab == null)
                    continue;

                if (!module.Prefab.StartsWith(request.BedsidePrefix, System.StringComparison.Ordinal))
                    continue;

                found.Add(module);
            }

            found.Sort((a, b) =>
            {
                var byRun = a.AxisFootprint.CompareTo(b.AxisFootprint);
                return byRun != 0 ? byRun : string.CompareOrdinal(a.Prefab, b.Prefab);
            });

            return found;
        }

        /// <summary>Which wall the anchor stands against — the NEAREST one, not the first within tolerance.</summary>
        private static WallRun HostWallOf(in RoomPropModule module, List<WallRun> runs,
            in RoomPropPlacement placement)
        {
            var rect = FootprintOf(placement, module);
            var best = default(WallRun);
            var bestGap = float.MaxValue;

            for (var i = 0; i < runs.Count; i++)
            {
                var gap = GapToWall(rect, runs[i]);
                if (gap > WallContact || gap >= bestGap)
                    continue;

                bestGap = gap;
                best = runs[i];
            }

            return best;
        }

        /// <summary>Where a placement's low edge sits along its wall right now.</summary>
        private static float CurrentLowEdge(in RoomPropPlacement placement, in WallRun host,
            in RoomPropModule module)
        {
            var rect = FootprintOf(placement, module);
            return host.RunsAlongX ? rect.xMin : rect.yMin;
        }

        /// <summary>A placement moved along its wall to a given low edge.</summary>
        private static RoomPropPlacement ShiftTo(in RoomPropPlacement placement, in WallRun host, float delta)
        {
            var pivot = placement.Pivot;
            if (host.RunsAlongX)
                pivot.x += delta;
            else
                pivot.z += delta;

            return new RoomPropPlacement(placement.Prefab, pivot, placement.Yaw, placement.Role,
                placement.ModuleIndex, placement.Guid);
        }

        /// <summary>The room's pieces except one, for a clash test that must not count the piece being moved.</summary>
        private static List<RoomPropPlacement> OtherThan(List<RoomPropPlacement> placed, int skip)
        {
            var rest = new List<RoomPropPlacement>(placed.Count);
            for (var i = 0; i < placed.Count; i++)
                if (i != skip)
                    rest.Add(placed[i]);

            return rest;
        }

        /// <summary>Stands one piece against one side of the bed, if the run between the two has room.</summary>
        private static int TrySeatBedside(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            List<RoomPropModule> candidates,
            in WallRun host,
            float edge,
            bool before,
            List<RoomPropPlacement> into,
            int salt)
        {
            var limit = before ? host.RunStart + request.EndInset : host.RunEnd - request.EndInset;
            var room = before ? edge - BedsideGap - limit : limit - edge - BedsideGap;
            if (room < MinFillRun)
                return 0;

            if (TryGetDoorInterval(host, request.Doorways, request.DoorBand, out var doorFrom, out var doorTo))
            {
                var low = before ? limit : edge + BedsideGap;
                var high = before ? edge - BedsideGap : limit;
                if (doorFrom < high && doorTo > low)
                    return 0;
            }

            for (var attempt = 0; attempt < candidates.Count; attempt++)
            {
                var module = candidates[(salt + attempt) % candidates.Count];
                var width = module.FootprintOn(host.RunsAlongX);

                if (width <= 0f || width > room + FitSlack)
                    continue;

                var lowEdge = before ? edge - BedsideGap - width : edge + BedsideGap;

                if (module.WallBacked &&
                    OverlapsWindow(host, lowEdge, lowEdge + width, request.Windows, request.WindowBand))
                    continue;

                var candidate = BuildPlacement(request, module, request.BedsideRole, host,
                    lowEdge - SeatedRunMin(module, host));

                if (ClashesWithAny(request, FootprintOf(candidate, module), into, catalog))
                    continue;

                into.Add(candidate);
                return 1;
            }

            return 0;
        }
    }
}
#endif
