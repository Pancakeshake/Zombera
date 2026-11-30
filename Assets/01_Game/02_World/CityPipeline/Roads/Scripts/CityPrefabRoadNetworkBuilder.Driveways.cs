using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    public sealed partial class CityPrefabRoadNetworkBuilder
    {
        /// <summary>
        ///     Resources path (no extension) of the driveway apron mesh.
        /// </summary>
        /// <remarks>
        ///     The asset is installed by AgentScripts/InstallApronAsset.cs, which also sizes it
        ///     to 3.0 x 2.5 m - the driveway opening by the sidewalk band's width.
        /// </remarks>
        private const string ApronMeshResourcePath = "Driveway_Apron_Mesh";

        [ContextMenu("Generate Driveway Meshes")]
        public void GenerateDrivewayMeshes()
        {
#if UNITY_EDITOR
            var networkRoot = ResolveRoadContentRoot();
            if (networkRoot == null)
            {
                Debug.LogWarning("[CityPrefabRoadNetworkBuilder] Road content root not found.", this);
                return;
            }

            var settings = roadNetworkSettings != null
                ? roadNetworkSettings
                : Resources.Load<RoadNetworkSettings>("RoadNetworkSettings");
            if (settings == null)
            {
                Debug.LogWarning("[CityPrefabRoadNetworkBuilder] RoadNetworkSettings not found.", this);
                return;
            }

            var material = RoadMeshBuilder.ResolveMaterial(null, settings);
            var requests = CollectDrivewayRequests();
            var placed = ProceduralDrivewayPlacer.PlaceDriveways(
                networkRoot,
                requests,
                ResolveGroundHeight,
                material,
                surfaceLiftMeters: 0.05f);

            // The apron, at each driveway crossing.
            //
            // Sourced from the CROSSING list, not from `requests`. The requests are built from
            // placed buildings' door anchors and come back empty whenever no buildings were
            // placed - measured, the bench scene builds named areas but no Lots, so this step
            // reported "driveway meshes=0 aprons=0" while 81 real crossings existed. The
            // crossings come from the lot terrain step and are what the sidewalk itself is
            // dished from, so an apron placed from them cannot disagree with its pavement.
            var aprons = 0;
            var apronMesh = ResolveApronMesh();
            if (apronMesh != null)
            {
                var apronMaterial = ProceduralCityBlockSidewalkBuilder.ResolveSidewalkMaterial(settings)
                                    ?? material;
                aprons = DrivewayApronPlacer.PlaceApronsAtCrossings(
                    networkRoot,
                    _drivewayCrossings,
                    ResolveGroundHeight,
                    apronMesh,
                    apronMaterial,
                    surfaceLiftMeters: 0.05f);
            }
            else
            {
                Debug.LogWarning(
                    "[CityPrefabRoadNetworkBuilder] Apron mesh missing — driveways placed without aprons.",
                    this);
            }

            Debug.Log(
                "[CityPrefabRoadNetworkBuilder] Placed driveway meshes=" + placed +
                " aprons=" + aprons + " crossings=" + _drivewayCrossings.Count + ".",
                this);
#endif
        }

#if UNITY_EDITOR
        /// <summary>
        ///     The apron mesh, from Resources so a built player can load it too.
        /// </summary>
        /// <remarks>
        ///     Resources rather than a serialized field on purpose. A serialized reference
        ///     would have to be wired by hand in the Inspector on whichever builder object a
        ///     scene happens to use, and a missing wire fails silently as "no aprons" - which
        ///     is exactly how the driveways came to exist without crossings in the first
        ///     place. A path is checkable and reports itself when absent.
        /// </remarks>
        private static Mesh ResolveApronMesh()
        {
            var mesh = Resources.Load<Mesh>(ApronMeshResourcePath);
            if (mesh == null)
            {
                Debug.LogWarning(
                    "[CityPrefabRoadNetworkBuilder] No apron mesh at Resources/" +
                    ApronMeshResourcePath + " - run AgentScripts/InstallApronAsset.cs.", null);
            }
            return mesh;
        }

        // Editor-only: driveway meshes are generated world content, and this reads
        // the placed-building door anchors (LotBuildingAnchor) and lot rects through
        // editor-only APIs. Nothing in a baked world calls it.
        private List<LotDrivewayRequest> CollectDrivewayRequests()
        {
            var requests = new List<LotDrivewayRequest>(64);
            var areasRoot = transform.Find("CityNamedAreas");
            if (areasRoot == null)
                return requests;

            var terrainLayout = DistrictLotTerrainLayout != null
                ? DistrictLotTerrainLayout
                : districtLotTerrainLayout;
            var defaultDriveWidth = terrainLayout != null
                ? terrainLayout.residential.drivewayWidthMeters
                : 3f;

            for (var a = 0; a < areasRoot.childCount; a++)
            {
                var area = areasRoot.GetChild(a);
                var lotsRoot = area.Find(CityPrefabResidentialLotBuilder.DistrictLotsContainerName)
                               ?? area.Find("Lots");
                if (lotsRoot == null)
                    continue;

                var areaMarker = area.GetComponent<CityNamedAreaMarker>();
                var zoneLayout = terrainLayout != null && areaMarker != null
                    ? terrainLayout.GetLayout(areaMarker.DistrictType)
                    : null;
                var driveWidth = zoneLayout != null ? zoneLayout.drivewayWidthMeters : defaultDriveWidth;

                var anchors = CollectPlacedBuildingAnchors(area);
                for (var i = 0; i < lotsRoot.childCount; i++)
                {
                    var lot = lotsRoot.GetChild(i);
                    var lotRect = CityDistrictLotPlacement.ExtractLotRect(lot);
                    if (lotRect.width < 4f || lotRect.height < 4f)
                        continue;

                    var building = FindBuildingAnchorForLot(lotRect, anchors);
                    if (!building.HasValue || !building.Value.HasDoor)
                        continue;

                    if (!TryResolveStreetPointForLot(lot, lotRect, building.Value.DoorXZ, out var streetPoint))
                        continue;

                    requests.Add(new LotDrivewayRequest(
                        streetPoint,
                        building.Value.DoorXZ,
                        driveWidth,
                        lot.GetHashCode()));
                }
            }

            return requests;
        }

        private static bool TryResolveStreetPointForLot(Transform lot, Rect lotRect, Vector2 doorXZ, out Vector2 streetPoint)
        {
            var facing = lot.GetComponent<CityLotFacingMarker>();
            if (facing != null && facing.TryGetResidentialFrontage(out var frontage))
            {
                var span = frontage.End - frontage.Start;
                var station = Mathf.Clamp01(Vector2.Dot(doorXZ - frontage.Start, span) / span.sqrMagnitude);
                streetPoint = frontage.Start + span * station;
                return true;
            }

            return TryResolveRectStreetPoint(lotRect, doorXZ, out streetPoint);
        }

        private static bool TryResolveRectStreetPoint(Rect lotRect, Vector2 doorXZ, out Vector2 streetPoint)
        {
            streetPoint = default;
            var center = lotRect.center;
            var toDoor = doorXZ - center;
            if (toDoor.sqrMagnitude < 0.01f)
                return false;

            var absX = Mathf.Abs(toDoor.x);
            var absY = Mathf.Abs(toDoor.y);
            if (absX >= absY)
            {
                streetPoint = toDoor.x > 0f
                    ? new Vector2(lotRect.xMax, doorXZ.y)
                    : new Vector2(lotRect.xMin, doorXZ.y);
            }
            else
            {
                streetPoint = toDoor.y > 0f
                    ? new Vector2(doorXZ.x, lotRect.yMax)
                    : new Vector2(doorXZ.x, lotRect.yMin);
            }

            return true;
        }
#endif
    }
}
