using UnityEngine;

namespace Zombera.World.City
{
    /// <summary>Fits a measured building and its door to the final terrain before placement is committed.</summary>
    internal static partial class CityDistrictLotPlacement
    {
#if UNITY_EDITOR
        private static bool TryFitPartialLot(
            DistrictLotPlacementRequest request,
            GameObject instance,
            BlockFace streetFace,
            Rect footprint,
            ref CityBuildingRoadFacingUtility.LotPlacementResult placement,
            out CityPartialLotGrading.Foundation foundation)
        {
            foundation = default;
            var grading = request.Lot.PartialGrading;
            if (!grading.Applies(footprint.center))
                return true;

            DoorSocketBuffer.Clear();
            CityDoorAnchorUtility.CollectDoorPositions(instance.transform, DoorSocketBuffer);
            var normal = CityBuildingRoadFacingUtility.GetRoadNormal(streetFace);
            var street = new Vector2(normal.x, normal.z);
            var fallback = footprint.center + Vector2.Scale(footprint.size * 0.5f, street);
            var door = CityDoorAnchorUtility.SelectStreetFacingDoor(DoorSocketBuffer, placement.WorldPosition, streetFace)
                       ?? new Vector3(fallback.x, instance.transform.position.y, fallback.y);
            var doorOffsetY = door.y - instance.transform.position.y;
            if (!grading.TryPlan(request.Lot.LotRect, footprint, new Vector2(door.x, door.z), doorOffsetY,
                    street, out foundation))
                return false;

            var deltaY = foundation.Floor - instance.transform.position.y;
            instance.transform.position += Vector3.up * deltaY;
            placement = new CityBuildingRoadFacingUtility.LotPlacementResult(
                placement.WorldPosition + Vector3.up * deltaY,
                placement.Rotation, placement.ExtentX, placement.ExtentZ, placement.Fits);
            return true;
        }

#endif
    }
}
