// OwnedHouseExclusion.cs
// Scope: the owned-house no-spawn zone. The player's home (and every faction-owned house) must hold no
// population record at all, not merely no household: a record that happened to be standing there would be
// refused by ZombieSpawner for the whole session, so the data layer keeps every position outside the house's
// footprint expanded by OwnedHouseExclusionMarginMeters.
//
// RULE (one rule, deterministic): a record inside an owned house's yaw-oriented footprint + margin is moved
// to the nearest point outside that rectangle (smallest penetration axis; ties push +X) and its cell index is
// recomputed from the new position. State, household and HomeHouseId are untouched, so conservation holds.
//
// Unity-free on purpose: popsim2d and the EditMode tests link this file unchanged.

using System;
using System.Collections.Generic;

namespace Zombera.World.Population
{
    /// <summary>Records the clamp moved out of an owned house, counted by the state they kept.</summary>
    public struct OwnedHouseClampResult
    {
        public int Moved;
        public int Alive;
        public int Infected;
        public int Collapsed;
        public int Turned;
        public int Dead;
        public int Fled;
        public int Sheltering;

        public void Record(int state)
        {
            Moved++;
            switch (state)
            {
                case (int)PersonState.Alive:
                    Alive++;
                    break;
                case (int)PersonState.Infected:
                    Infected++;
                    break;
                case (int)PersonState.Collapsed:
                    Collapsed++;
                    break;
                case (int)PersonState.Turned:
                    Turned++;
                    break;
                case (int)PersonState.Dead:
                    Dead++;
                    break;
                case (int)PersonState.Fled:
                    Fled++;
                    break;
                default:
                    Sheltering++;
                    break;
            }
        }

        public int InState(int state)
        {
            switch (state)
            {
                case (int)PersonState.Alive: return Alive;
                case (int)PersonState.Infected: return Infected;
                case (int)PersonState.Collapsed: return Collapsed;
                case (int)PersonState.Turned: return Turned;
                case (int)PersonState.Dead: return Dead;
                case (int)PersonState.Fled: return Fled;
                default: return Sheltering;
            }
        }
    }

    /// <summary>Owned-house bounds test and the deterministic clamp-out used by generation and ownership.</summary>
    public static class OwnedHouseExclusion
    {
        /// <summary>How far beyond an owned house's footprint a population record is kept (metres).</summary>
        public const float OwnedHouseExclusionMarginMeters = 3f;

        /// <summary>Pushes the clamped point a hair past the margin so a float round-trip cannot land inside.</summary>
        private const float ClampEpsilonMeters = 0.01f;

        private const float DegreesToRadians = (float)(Math.PI / 180.0);

        /// <summary>True when any house in the list is owned.</summary>
        public static bool HasOwnedHouse(IList<HouseRecord> houses)
        {
            if (houses == null) return false;
            for (var i = 0; i < houses.Count; i++)
                if (houses[i].OwnedByPlayer) return true;
            return false;
        }

        /// <summary>True when the point lies inside the house's footprint + margin (boundary included).</summary>
        public static bool IsInside(in HouseRecord house, float x, float z)
        {
            HalfExtents(house, out var halfX, out var halfZ);
            ToLocal(house, x, z, out var localX, out var localZ);
            return Math.Abs(localX) <= halfX && Math.Abs(localZ) <= halfZ;
        }

        /// <summary>
        ///     Moves the point to the nearest point outside the house's footprint + margin. Returns false when it
        ///     was already outside (the coordinates are then untouched).
        /// </summary>
        public static bool TryMoveOutside(in HouseRecord house, ref float x, ref float z)
        {
            HalfExtents(house, out var limitX, out var limitZ);
            ToLocal(house, x, z, out var localX, out var localZ);
            var distanceX = Math.Abs(localX);
            var distanceZ = Math.Abs(localZ);
            if (distanceX > limitX || distanceZ > limitZ) return false;

            // The nearest edge is the axis with the smaller penetration. Ties go to X, deterministically.
            if (limitX - distanceX <= limitZ - distanceZ)
                localX = (localX < 0f ? -1f : 1f) * (limitX + ClampEpsilonMeters);
            else
                localZ = (localZ < 0f ? -1f : 1f) * (limitZ + ClampEpsilonMeters);

            FromLocal(house, localX, localZ, out x, out z);
            return true;
        }

        /// <summary>
        ///     Clamps every record inside an owned house. <paramref name="onlyHouse" /> limits the pass to one
        ///     house index (the house that just became owned); a negative value checks every owned house.
        /// </summary>
        public static OwnedHouseClampResult Apply(PopulationStore store, IList<HouseRecord> houses,
            int onlyHouse = -1)
        {
            var result = new OwnedHouseClampResult();
            if (store == null || houses == null || houses.Count == 0) return result;
            if (onlyHouse >= houses.Count) return result;

            var first = onlyHouse >= 0 ? onlyHouse : 0;
            var last = onlyHouse >= 0 ? onlyHouse : houses.Count - 1;
            var field = store.Field;
            for (var person = 0; person < store.PersonCount; person++)
            {
                var x = store.X[person];
                var z = store.Z[person];
                if (!MoveOutsideAny(houses, first, last, ref x, ref z)) continue;
                store.X[person] = x;
                store.Z[person] = z;
                if (field != null) store.CellId[person] = field.CellIndexAt(x, z);
                Record(store, store.State[person], ref result);
            }

            if (result.Moved > 0 && field != null && store.PeopleByCell != null)
                store.BuildPeopleByCell(field.CellCount);
            return result;
        }

        /// <summary>Records inside any owned house's footprint + margin. Diagnostic and invariant use.</summary>
        public static int CountInside(PopulationStore store, IList<HouseRecord> houses, int onlyHouse = -1)
        {
            if (store == null || houses == null || houses.Count == 0) return 0;
            if (onlyHouse >= houses.Count) return 0;

            var first = onlyHouse >= 0 ? onlyHouse : 0;
            var last = onlyHouse >= 0 ? onlyHouse : houses.Count - 1;
            var inside = 0;
            for (var person = 0; person < store.PersonCount; person++)
                if (InsideAny(houses, first, last, store.X[person], store.Z[person])) inside++;
            return inside;
        }

        private static bool MoveOutsideAny(IList<HouseRecord> houses, int first, int last, ref float x, ref float z)
        {
            for (var houseIndex = first; houseIndex <= last; houseIndex++)
            {
                var house = houses[houseIndex];
                if (!house.OwnedByPlayer) continue;
                if (TryMoveOutside(house, ref x, ref z)) return true;
            }

            return false;
        }

        private static bool InsideAny(IList<HouseRecord> houses, int first, int last, float x, float z)
        {
            for (var houseIndex = first; houseIndex <= last; houseIndex++)
            {
                var house = houses[houseIndex];
                if (!house.OwnedByPlayer) continue;
                if (IsInside(house, x, z)) return true;
            }

            return false;
        }

        private static void Record(PopulationStore store, int state, ref OwnedHouseClampResult result)
        {
            result.Record(state);
            store.OwnedHouseExclusionMoves++;
            if (state >= 0 && state < store.OwnedHouseExclusionMovesByState.Length)
                store.OwnedHouseExclusionMovesByState[state]++;
        }

        private static void HalfExtents(in HouseRecord house, out float halfX, out float halfZ)
        {
            halfX = Math.Max(0f, house.FootprintX) * 0.5f + OwnedHouseExclusionMarginMeters;
            halfZ = Math.Max(0f, house.FootprintZ) * 0.5f + OwnedHouseExclusionMarginMeters;
        }

        /// <summary>World -> house space: local X is across the footprint, local Z is along its yaw.</summary>
        private static void ToLocal(in HouseRecord house, float x, float z, out float localX, out float localZ)
        {
            var yaw = house.YawDegrees * DegreesToRadians;
            var sin = (float)Math.Sin(yaw);
            var cos = (float)Math.Cos(yaw);
            var dx = x - house.X;
            var dz = z - house.Z;
            localX = dx * cos - dz * sin;
            localZ = dx * sin + dz * cos;
        }

        private static void FromLocal(in HouseRecord house, float localX, float localZ, out float x, out float z)
        {
            var yaw = house.YawDegrees * DegreesToRadians;
            var sin = (float)Math.Sin(yaw);
            var cos = (float)Math.Cos(yaw);
            x = house.X + localX * cos + localZ * sin;
            z = house.Z - localX * sin + localZ * cos;
        }
    }
}
