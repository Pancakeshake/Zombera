using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>Supplies final road and terrain geometry to lot placement during a WorldBuilder run.</summary>
    public sealed partial class CityPrefabRoadNetworkBuilder
    {
        public Func<Vector2, bool> PartialLotGrading { get; set; }

#if UNITY_EDITOR
        private CityPartialLotGrading _activeLotGrading;
        private readonly List<Vector3> _gridBuildingDoors = new();

        private CityPartialLotGrading CreatePartialLotGrading(RoadNetworkSettings settings)
        {
            if (PartialLotGrading == null || settings == null || !settings.enablePartialCityGrading)
                return null;

            EnsureRoadCache();
            var roads = _lastGeneratedRoadNetwork != null ? _lastGeneratedRoadNetwork.Roads : _cachedRoadPolylines;
            if (roads == null || roads.Count == 0)
                return null;

            return new CityPartialLotGrading(PartialLotGrading, ResolveGroundHeight, IsWaterProtected,
                roads, _lastJunctionRegistry, settings, RecordGeneratedContentUndo);
        }

        private bool TryFitGridFoundation(
            GameObject instance, CityNamedAreaMarker marker, Rect footprint, CityNamedAreaBuildingPlacement placement,
            out CityNamedAreaBuildingPlacement fitted, out CityPartialLotGrading.Foundation foundation)
        {
            fitted = placement;
            foundation = default;
            if (_activeLotGrading == null || !_activeLotGrading.Applies(footprint.center))
                return true;

            var face = CityBuildingRoadFacingUtility.ResolveLotStreetFace(footprint, marker.BoundsXZ);
            var road = CityBuildingRoadFacingUtility.GetRoadNormal(face);
            var street = new Vector2(road.x, road.z);
            var fallback = footprint.center + Vector2.Scale(footprint.size * 0.5f, street);
            _gridBuildingDoors.Clear();
            CityDoorAnchorUtility.CollectDoorPositions(instance.transform, _gridBuildingDoors);
            var door = CityDoorAnchorUtility.SelectStreetFacingDoor(_gridBuildingDoors, placement.WorldPosition, face)
                       ?? new Vector3(fallback.x, instance.transform.position.y, fallback.y);
            if (!_activeLotGrading.TryPlan(marker.BoundsXZ, footprint, new Vector2(door.x, door.z),
                    door.y - instance.transform.position.y, street, out foundation))
                return false;

            var lift = Vector3.up * (foundation.Floor - instance.transform.position.y);
            instance.transform.position += lift;
            fitted = new CityNamedAreaBuildingPlacement(
                placement.Entry, placement.WorldPosition + lift, placement.Rotation, placement.UseProxy);
            return true;
        }
#endif
    }
}
