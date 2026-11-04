using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Pole / lamp separation for <see cref="CityPowerLinePlacer"/> (brief 27). Lamps are placed
    ///     by the stage before poles (ids 28 / 29) and their slots are world multiples of 30 m; pole
    ///     slots are world multiples of 40 m, so the two coincide every 120 m. A planned pole that
    ///     would stand within <see cref="LampClearanceMeters"/> of a lamp moves
    ///     <see cref="LampShiftMeters"/> along its own frontage line, always in the increasing-axis
    ///     direction (the coincident slots make that a fixed, deterministic direction).
    /// </summary>
    /// <remarks>
    ///     Lamps are found from the instances the builder already placed under its "Road Lamps"
    ///     container, not from the placement grid: every ground item stamps the same
    ///     <c>StreetGridFlags.OccupiedGround</c> bit, so a grid hit cannot tell a lamp from a signal,
    ///     sign, bench, tree or another pole. Poles still only stamp occupancy (the brief-17 §1
    ///     ruling); this moves a pole, it never rejects one. A shift that would land on kerb,
    ///     carriageway, building or driveway, or within 1 m of another lamp, keeps the original slot
    ///     and is counted as <c>keptInPlace</c>.
    /// </remarks>
    public static partial class CityPowerLinePlacer
    {
        private const string LampsContainerName = "Road Lamps";
        private const float LampClearanceMeters = 1f;
        private const float LampShiftMeters = 2f;

        /// <summary>
        ///     Reads the centres of the lamps the previous stage placed under the road content root.
        ///     A missing container means no lamp was placed, so no pole is moved.
        /// </summary>
        internal static void CollectPlacedLamps(Transform networkRoot, List<Vector2> lamps)
        {
            if (networkRoot == null || lamps == null)
                return;

            var container = networkRoot.Find(LampsContainerName);
            if (container == null)
                return;

            for (var i = 0; i < container.childCount; i++)
            {
                var position = container.GetChild(i).position;
                lamps.Add(new Vector2(position.x, position.z));
            }
        }

        /// <summary>
        ///     Frontage-major sort, duplicate-slot collapse, then the lamp shift. This is the single
        ///     resolution path <see cref="PlaceForHub"/> uses; the product check calls it directly so
        ///     it measures the shipped decision and not a post-process copy.
        /// </summary>
        internal static List<PoleCandidate> ResolveCandidates(
            List<PoleCandidate> candidates,
            IReadOnlyList<Vector2> lamps,
            StreetPlacementGrid grid,
            out int shifted,
            out int keptInPlace)
        {
            shifted = 0;
            keptInPlace = 0;
            candidates.Sort(CompareByGridPosition);

            var placed = new List<PoleCandidate>(candidates.Count);
            var lastOriginal = Vector2.zero;
            for (var i = 0; i < candidates.Count; i++)
            {
                var candidate = candidates[i];
                if (placed.Count > 0 &&
                    Vector2.Distance(candidate.PositionXZ, lastOriginal) < DuplicateSlotEpsilonMeters)
                    continue; // same grid slot claimed by two neighbouring lots
                lastOriginal = candidate.PositionXZ;

                var moved = ShiftAwayFromLamp(candidate, lamps, grid);
                if (moved.HasValue)
                {
                    shifted++;
                    placed.Add(moved.Value);
                    continue;
                }

                if (IsNearLamp(candidate.PositionXZ, lamps))
                    keptInPlace++;
                placed.Add(candidate);
            }

            return placed;
        }

        /// <summary>
        ///     The moved slot, or null when the pole is already clear or the move was refused. A pole
        ///     that is near a lamp but cannot move is counted by the caller.
        /// </summary>
        private static PoleCandidate? ShiftAwayFromLamp(
            PoleCandidate candidate,
            IReadOnlyList<Vector2> lamps,
            StreetPlacementGrid grid)
        {
            if (!IsNearLamp(candidate.PositionXZ, lamps))
                return null;

            // The pole and lamp share an along-street slot at every 120 m beat, so +2 m is both the
            // measured fix and a direction that does not depend on which lamp happened to be nearest.
            var moved = ShiftAlongFrontage(candidate);
            if (IsNearLamp(moved.PositionXZ, lamps) || !IsClearOfBlockedGround(grid, moved.PositionXZ))
                return null;
            return moved;
        }

        private static bool IsNearLamp(Vector2 point, IReadOnlyList<Vector2> lamps)
        {
            if (lamps == null)
                return false;

            for (var i = 0; i < lamps.Count; i++)
                if (Vector2.SqrMagnitude(point - lamps[i]) < LampClearanceMeters * LampClearanceMeters)
                    return true;
            return false;
        }

        private static PoleCandidate ShiftAlongFrontage(PoleCandidate candidate)
        {
            var along = candidate.Along + LampShiftMeters;
            var position = candidate.IsHorizontal
                ? new Vector2(along, candidate.PositionXZ.y)
                : new Vector2(candidate.PositionXZ.x, along);
            return new PoleCandidate(position, candidate.Facing, candidate.IsHorizontal, candidate.Line);
        }

        /// <summary>
        ///     The shift may only stay on the same frontage line's clear ground: not on the kerb or
        ///     carriageway, not inside a building footprint, and not on a driveway or door path.
        ///     The EXACT centre kind is used, not the conservative band: the conservative raster
        ///     reports the outer ~0.35 m of the footpath as kerb, which is the pole line itself.
        /// </summary>
        private static bool IsClearOfBlockedGround(StreetPlacementGrid grid, Vector2 position)
        {
            if (grid == null || !grid.BoundsXZ.Contains(position))
                return true;

            var kind = grid.KindAtExact(position);
            if (kind == StreetCellKind.Kerb || kind == StreetCellKind.Carriageway ||
                kind == StreetCellKind.Building || kind == StreetCellKind.Driveway)
                return false;

            var flags = grid.FlagsAt(position);
            return (flags & (StreetGridFlags.BuildingFootprint | StreetGridFlags.DoorPath)) == 0;
        }
    }
}
