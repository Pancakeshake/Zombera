using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Owns the layered street-placement grid for this city hub: builds it once (stage
    ///     <c>BuildStreetPlacementGrid</c>, id 53), hands it to every placer, and drops it when an
    ///     input owner changes. Inspector / ranged runs call <see cref="EnsurePlacementGrid" /> so a
    ///     partial run still gets one.
    /// </summary>
    public sealed partial class CityPrefabRoadNetworkBuilder
    {
        [NonSerialized] private StreetPlacementGrid _placementGrid;
        [NonSerialized] private StreetPlacementGridBuildReport _placementGridReport;

        public StreetPlacementGrid PlacementGrid => _placementGrid;
        public StreetPlacementGridBuildReport PlacementGridReport => _placementGridReport;

        /// <summary>Rasterise the city once. Idempotent; a second call rebuilds from current inputs.</summary>
        [ContextMenu("Build Street Placement Grid")]
        public void BuildStreetPlacementGrid()
        {
#if UNITY_EDITOR
            // Lots and buildings are editor-only inputs; a player has neither, so it keeps the
            // legacy per-item tests (a null grid) rather than rasterising a map with holes.
            var input = BuildPlacementGridInput();
            var grid = StreetPlacementGridBuilder.Build(input, out var report);
            _placementGrid = grid;
            _placementGridReport = report;
            Debug.Log("[CityPrefabRoadNetworkBuilder] " + report.Describe(), this);
#endif
        }

        /// <summary>The consumed-once entry point every placer call site uses (EnsureRoadCache pattern).</summary>
        public StreetPlacementGrid EnsurePlacementGrid()
        {
#if UNITY_EDITOR
            if (_placementGrid == null)
                BuildStreetPlacementGrid();
#endif
            return _placementGrid;
        }

        /// <summary>Drop the grid; the five input owners and ResetGeneratedWorld call this.</summary>
        public void InvalidatePlacementGrid()
        {
            _placementGrid = null;
            _placementGridReport = default;
        }

        private StreetPlacementGridInput BuildPlacementGridInput()
        {
            var settings = ResolveRoadSettings();
            var input = new StreetPlacementGridInput
            {
                KerbWidthMeters = settings != null ? Mathf.Max(0f, settings.kerbWidthMeters) : 0.4f,
                SidewalkWidthMeters = settings != null && settings.spawnProceduralSidewalkMeshes
                    ? Mathf.Max(0.1f, settings.proceduralSidewalkWidthMeters)
                    : 0f
            };

            EnsureRoadCache();
            var roads = _lastGeneratedRoadNetwork != null ? _lastGeneratedRoadNetwork.Roads : _cachedRoadPolylines;
            if (roads != null)
            {
                for (var i = 0; i < roads.Count; i++)
                {
                    var road = roads[i];
                    if (road?.pointsXZ == null || road.pointsXZ.Count < 2)
                        continue;
                    var half = settings != null
                        ? settings.ResolveCarriagewayHalfWidthMeters(road.roadClass)
                        : Mathf.Max(0.5f, road.widthMeters) * 0.5f;
                    input.Roads.Add(new StreetPlacementRoadBand
                    {
                        PointsXZ = road.pointsXZ,
                        CarriagewayHalfWidthMeters = half
                    });
                }
            }

            var kerb = input.KerbWidthMeters;
            for (var i = 0; i < _lastJunctionRegistry.Count; i++)
            {
                var junction = _lastJunctionRegistry[i];
                input.Junctions.Add(new StreetPlacementJunctionBand
                {
                    CenterXZ = junction.PositionXZ,
                    RadiusMeters = Mathf.Max(0.5f, junction.RoadWidthMeters * 0.5f + kerb)
                });
            }

            for (var i = 0; i < _drivewayCrossings.Count; i++)
                AddRectAsPath(input.Driveways, _drivewayCrossings[i].BoundsXZ);

            var areasRoot = transform.Find(CityNamedAreasContainerName);
            if (areasRoot != null)
                CollectAreaGeometry(areasRoot, input);

            return input;
        }

        private void CollectAreaGeometry(Transform areasRoot, StreetPlacementGridInput input)
        {
            for (var a = 0; a < areasRoot.childCount; a++)
            {
                var area = areasRoot.GetChild(a);
                var marker = area.GetComponent<CityNamedAreaMarker>();
                if (marker == null)
                    continue;

                var outline = marker.GetHubShiftedOutlineXZ();
                if (outline != null && outline.Count >= 3)
                {
                    input.Blocks.Add(new StreetPlacementBlockOutline
                    {
                        OutlineXZ = new List<Vector2>(outline),
                        BoundsXZ = marker.GetHubShiftedBoundsXZ()
                    });
                }

                if (marker.DistrictType == CityDistrictType.Park)
                {
                    input.Parcels.Add(new StreetPlacementParcel
                    {
                        BoundsXZ = marker.GetHubShiftedBoundsXZ(),
                        IsPark = true
                    });
                }

#if UNITY_EDITOR
                CollectLots(area, marker, input);
#endif
            }
        }

#if UNITY_EDITOR
        private static void CollectLots(Transform area, CityNamedAreaMarker marker,
            StreetPlacementGridInput input)
        {
            var lotsRoot = area.Find(CityPrefabResidentialLotBuilder.DistrictLotsContainerName)
                ?? area.Find("ResidentialLots");
            if (lotsRoot == null)
                return;

            var anchors = CollectBuildingAnchors(
                area.Find(CityDistrictLotPlacement.PlacedBuildingsContainerName));
            var blockBounds = marker.GetHubShiftedBoundsXZ();

            for (var l = 0; l < lotsRoot.childCount; l++)
            {
                var lot = lotsRoot.GetChild(l);
                var lotRect = CityDistrictLotPlacement.ExtractLotRect(lot);
                if (lotRect.width < 0.5f || lotRect.height < 0.5f)
                    continue;

                input.Parcels.Add(new StreetPlacementParcel { BoundsXZ = lotRect });

                var facing = lot.GetComponent<CityLotFacingMarker>();
                var face = facing != null
                    ? facing.streetFace
                    : CityBuildingRoadFacingUtility.ResolveLotStreetFace(lotRect, blockBounds);
                for (var i = 0; i < anchors.Count; i++)
                {
                    if (!lotRect.Contains(anchors[i].footprintXZ.center))
                        continue;
                    var door = new Vector2(anchors[i].doorAnchorWorld.x, anchors[i].doorAnchorWorld.z);
                    input.Buildings.Add(new StreetPlacementBuildingPad
                    {
                        FootprintXZ = anchors[i].footprintXZ,
                        DoorXZ = door,
                        DoorPathEndXZ = DoorPathEnd(lotRect, face, door),
                        HasDoorPath = anchors[i].hasDoorAnchor,
                        DoorPathWidthMeters = 1f
                    });
                    break;
                }
            }
        }

        private static List<CityBuildingStreetFacingMarker> CollectBuildingAnchors(Transform placedBuildings)
        {
            var anchors = new List<CityBuildingStreetFacingMarker>();
            if (placedBuildings == null)
                return anchors;
            for (var i = 0; i < placedBuildings.childCount; i++)
            {
                var marker = placedBuildings.GetChild(i).GetComponent<CityBuildingStreetFacingMarker>();
                if (marker != null && marker.footprintXZ.width >= 0.5f && marker.footprintXZ.height >= 0.5f)
                    anchors.Add(marker);
            }

            return anchors;
        }

        private static Vector2 DoorPathEnd(Rect lotRect, BlockFace face, Vector2 door)
        {
            switch (face)
            {
                case BlockFace.South:
                    return new Vector2(Mathf.Clamp(door.x, lotRect.xMin, lotRect.xMax), lotRect.yMin);
                case BlockFace.North:
                    return new Vector2(Mathf.Clamp(door.x, lotRect.xMin, lotRect.xMax), lotRect.yMax);
                case BlockFace.West:
                    return new Vector2(lotRect.xMin, Mathf.Clamp(door.y, lotRect.yMin, lotRect.yMax));
                default:
                    return new Vector2(lotRect.xMax, Mathf.Clamp(door.y, lotRect.yMin, lotRect.yMax));
            }
        }
#endif

        private static void AddRectAsPath(List<StreetPlacementPath> paths, Rect rect)
        {
            if (rect.width <= 0.01f || rect.height <= 0.01f)
                return;
            if (rect.width >= rect.height)
            {
                paths.Add(new StreetPlacementPath
                {
                    StartXZ = new Vector2(rect.xMin, rect.center.y),
                    EndXZ = new Vector2(rect.xMax, rect.center.y),
                    WidthMeters = rect.height
                });
            }
            else
            {
                paths.Add(new StreetPlacementPath
                {
                    StartXZ = new Vector2(rect.center.x, rect.yMin),
                    EndXZ = new Vector2(rect.center.x, rect.yMax),
                    WidthMeters = rect.width
                });
            }
        }
    }
}
