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

            var narrowest = float.MaxValue;
            for (var i = 0; i < candidates.Count; i++)
                narrowest = Mathf.Min(narrowest, candidates[i].FootprintOn(true));

            var runs = BuildWallRuns(request.Interior);
            var host = HostWallOf(anchorModule, runs, into[anchorIndex]);
            if (host.Id < 0)
                return;

            var bedLength = anchorModule.FootprintOn(host.RunsAlongX);
            if (bedLength <= 0f)
                return;

            // ── FIND THE BEST POSITION ON THIS WALL ───────────────────────────────────────────────────────────
            var seat = BestSeat(request, catalog, host, bedLength, narrowest, into, anchorIndex);

            if (!seat.Found)
            {
                Debug.LogWarning($"[PropPlacement] {request.Label}: no position on wall {host.Id} clears a " +
                                 $"doorway by {BedDoorClearance:F1} m — the bed is left where the required set " +
                                 $"put it.");
                return;
            }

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
        ///     The best position for the bed along its wall: most tables first, then the most door clearance.
        /// </summary>
        /// <remarks>
        ///     SWEPT RATHER THAN SOLVED, because what makes a position good is not smooth — the table count steps
        ///     at the point the second side gains room, and the door gap steps at the doorway's edge — so the best
        ///     position is at an edge of one of those steps and a sweep finds it. At 50 mm over a 9 m wall that is
        ///     180 cheap tests.
        /// </remarks>
        private static Seat BestSeat(
            in RoomPlacementRequest request,
            IReadOnlyList<RoomPropModule> catalog,
            in WallRun host,
            float bedLength,
            float narrowest,
            List<RoomPropPlacement> into,
            int anchorIndex)
        {
            var low = host.RunStart + request.EndInset;
            var high = host.RunEnd - request.EndInset - bedLength;
            if (high < low)
                return default;

            var rest = OtherThan(into, anchorIndex);
            var module = ModuleOf(catalog, into[anchorIndex]);

            var best = default(Seat);
            var bestTables = -1;
            var bestDoor = -1f;

            for (var edge = low; edge <= high + 0.0001f; edge += SeatStep)
            {
                var candidate = BuildPlacement(request, module, module.Role, host,
                    edge - SeatedRunMin(module, host));

                if (OverlapsWindow(host, edge, edge + bedLength, request.Windows, request.WindowBand))
                    continue;

                if (ClashesWithAny(FootprintOf(candidate, module), rest, catalog))
                    continue;

                var rect = FootprintOf(candidate, module);
                var doorGap = DoorGap(rect, request.Doorways);

                // A POSITION INSIDE THE CLEARANCE IS NOT A CANDIDATE while any other is: it is the one thing the
                // bed must not do.
                if (doorGap < BedDoorClearance - 0.001f)
                    continue;

                var tables = TablesBeside(request, host, edge, bedLength, narrowest);

                // MORE TABLES WINS, THEN MORE DOOR CLEARANCE. Two tables is the arrangement being asked for; a
                // bed in a corner gets one, which is the stated exception.
                if (tables < bestTables)
                    continue;

                if (tables == bestTables && best.Found && doorGap <= bestDoor)
                    continue;

                best = new Seat(true, edge, tables, doorGap, candidate);
                bestTables = tables;
                bestDoor = doorGap;
            }

            return best;
        }

        /// <summary>How many sides of a bed at this position have room for a piece.</summary>
        private static int TablesBeside(
            in RoomPlacementRequest request, in WallRun host, float lowEdge, float bedLength, float narrowest)
        {
            var tables = 0;

            if (lowEdge - BedsideGap - (host.RunStart + request.EndInset) >= narrowest - FitSlack)
                tables++;

            if (host.RunEnd - request.EndInset - (lowEdge + bedLength) - BedsideGap >= narrowest - FitSlack)
                tables++;

            return tables;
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

                if (ClashesWithAny(FootprintOf(candidate, module), into, catalog))
                    continue;

                into.Add(candidate);
                return 1;
            }

            return 0;
        }
    }
}
#endif
