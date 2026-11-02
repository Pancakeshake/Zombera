// Pure "the unit is leaving its own house" rule for the partial-path auto-open pass. The door that leads out can
// be behind the unit, so the normal ahead test rejects exactly the door the route needs. No Unity AI types: the
// offline host can exercise the choice over plain Vector3[] corners and candidate doors.

using UnityEngine;

namespace Zombera.Interiors
{
    public static class HouseDoorExteriorRule
    {
        /// <summary>House id used when the unit is not inside a house.</summary>
        public const int NoHouse = -1;

        /// <summary>
        ///     True when the plan edge under <paramref name="door" /> has occupied cells on exactly one side.
        ///     The cell grid is the house's own data, so a plan with several exterior doors keeps all of them;
        ///     <c>isFront</c> marks only the front one.
        /// </summary>
        public static bool IsExteriorDoor(HousePlanData plan, HouseDoorRecord door)
        {
            if (plan == null || door == null) return false;

            return door.vertical
                ? plan.IsExteriorVEdge(door.storey, door.line, door.span)
                : plan.IsExteriorHEdge(door.storey, door.line, door.span);
        }

        /// <summary>
        ///     The exterior-door branch runs only for a unit inside a house whose clicked point is outside that
        ///     same house. A target inside it keeps the old near-corner choice; a unit outside gets no bypass.
        /// </summary>
        public static bool UseExteriorDoor(bool unitInsideHouse, bool targetInsideSameHouse) =>
            unitInsideHouse && !targetInsideSameHouse;

        /// <summary>
        ///     True when the door is one of the containing house's exterior doors, so it may qualify even though
        ///     it is behind the unit or outside the corner radius.
        /// </summary>
        public static bool CanQualifyBehindUnit(int unitHouseId, int doorHouseId, bool doorExterior) =>
            unitHouseId != NoHouse && doorHouseId == unitHouseId && doorExterior;

        /// <summary>
        ///     Selects the closed, unlocked, ground-floor door for an order. Interior doors keep the normal
        ///     near-corner / between-unit-and-target rule; while the unit is leaving its own house, one of that
        ///     house's exterior doors may skip that rule and is then preferred over every interior choice. Each
        ///     group is ranked nearest to the partial path's last corner.
        /// </summary>
        public static bool TryFindDoor(
            Vector3[] corners,
            int cornerCount,
            HouseDoorCandidate[] doors,
            int doorCount,
            Vector3 unitPosition,
            Vector3 originalTarget,
            float cornerRadius,
            DoorAutoOpenOrder order,
            bool unitInsideHouse,
            bool targetInsideSameHouse,
            int unitHouseId,
            out int candidateIndex)
        {
            candidateIndex = -1;
            if (corners == null || doors == null || cornerCount <= 0 || doorCount <= 0) return false;

            var useExterior = UseExteriorDoor(unitInsideHouse, targetInsideSameHouse);
            var lastCorner = corners[cornerCount - 1];
            var cornerRadiusSqr = cornerRadius * cornerRadius;
            var bestExterior = float.MaxValue;
            var bestInterior = float.MaxValue;
            var exteriorIndex = -1;
            var interiorIndex = -1;

            for (var i = 0; i < doorCount; i++)
            {
                var door = doors[i];
                if (!TryClassify(in door, unitPosition, originalTarget, lastCorner, cornerRadiusSqr, order,
                        useExterior, unitHouseId, out var exterior)) continue;

                var distance = HorizontalSqrDistance(door.Center, lastCorner);
                if (exterior) bestExterior = Consider(distance, i, bestExterior, ref exteriorIndex);
                else bestInterior = Consider(distance, i, bestInterior, ref interiorIndex);
            }

            candidateIndex = exteriorIndex >= 0 ? exteriorIndex : interiorIndex;
            return candidateIndex >= 0;
        }

        /// <summary>Classifies one door: eligible, not already opened, then exterior-bypass or the normal rule.</summary>
        private static bool TryClassify(
            in HouseDoorCandidate door,
            Vector3 unitPosition,
            Vector3 originalTarget,
            Vector3 lastCorner,
            float cornerRadiusSqr,
            DoorAutoOpenOrder order,
            bool useExterior,
            int unitHouseId,
            out bool exterior)
        {
            exterior = false;
            if (!IsEligible(in door)) return false;
            if (order != null && order.WasDoorOpened(door.HouseId, door.DoorIndex)) return false;

            exterior = useExterior && CanQualifyBehindUnit(unitHouseId, door.HouseId, door.Exterior);
            return exterior || PassesNormalPathRule(in door, unitPosition, originalTarget, lastCorner,
                cornerRadiusSqr);
        }

        /// <summary>Keeps the nearer of two same-group doors and returns the winning distance.</summary>
        private static float Consider(float distance, int index, float bestDistance, ref int bestIndex)
        {
            if (distance >= bestDistance) return bestDistance;

            bestIndex = index;
            return distance;
        }

        private static bool PassesNormalPathRule(
            in HouseDoorCandidate door,
            Vector3 unitPosition,
            Vector3 originalTarget,
            Vector3 lastCorner,
            float cornerRadiusSqr)
        {
            if (!HouseDoorPathFinder.IsDoorAheadOfUnit(unitPosition, originalTarget, door.Center)) return false;

            return HorizontalSqrDistance(door.Center, lastCorner) <= cornerRadiusSqr
                   || HouseDoorPathFinder.IsDoorBetweenUnitAndTarget(
                       unitPosition, originalTarget, door.Center, door.Outward);
        }

        private static bool IsEligible(in HouseDoorCandidate door) =>
            door.Storey == 0 && !door.Open && !door.Locked;

        private static float HorizontalSqrDistance(Vector3 a, Vector3 b)
        {
            var dx = a.x - b.x;
            var dz = a.z - b.z;
            return dx * dx + dz * dz;
        }
    }
}
