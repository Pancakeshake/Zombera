using UnityEngine;

namespace Zombera.World.Roads
{
    /// <summary>
    ///     Places the driveway apron - the slab a vehicle crosses between the carriageway and
    ///     the dropped kerb - at the street end of each driveway.
    /// </summary>
    /// <remarks>
    ///     <para>
    ///         WHY THE APRON IS PLACED FROM THE STREET POINT AND THE DOOR DIRECTION. The apron
    ///         belongs at the kerb, not along the driveway: it is the crossing, not the drive.
    ///         A <see cref="LotDrivewayRequest" /> already carries both ends, and the street
    ///         point is by construction where the driveway meets the road, so the slab is
    ///         centred there and turned to face along the driveway. Nothing has to be
    ///         re-derived from lot geometry, which is where the earlier hand-built prototypes
    ///         kept going wrong.
    ///     </para>
    ///     <para>
    ///         THE MESH IS 3.0 x 2.5 m ALREADY. Width along the street is the driveway opening
    ///         and depth across the pavement is the sidewalk band's own width, both measured
    ///         values, so this code does no scaling. Doing it here instead would mean the
    ///         asset and the code could disagree about the apron's size, and only one of them
    ///         is inspectable in the editor.
    ///     </para>
    /// </remarks>
    public static partial class DrivewayApronPlacer
    {
        private const float ApronHalfDepthMeters = 1.25f;
        private const float MaxTerrainPitchDegrees = 18f;

        /// <summary>
        ///     Places one apron per request. Returns how many were placed.
        /// </summary>
        /// <param name="parent">Road content root; the aprons go in the Driveways folder.</param>
        /// <param name="requests">The same requests the driveway strips are built from.</param>
        /// <param name="resolveHeight">Terrain height sampler, matching the strips'.</param>
        /// <param name="apronMesh">The apron mesh, already at its final size.</param>
        /// <param name="material">Concrete, normally resolved from the same settings as the pavement.</param>
        /// <param name="surfaceLiftMeters">Lift above the sampled ground, as the strips use.</param>
        public static int PlaceAprons(
            Transform parent,
            System.Collections.Generic.IReadOnlyList<LotDrivewayRequest> requests,
            System.Func<Vector2, float> resolveHeight,
            Mesh apronMesh,
            Material material,
            float surfaceLiftMeters = 0.05f)
        {
            if (parent == null || requests == null || requests.Count == 0)
                return 0;
            if (resolveHeight == null || apronMesh == null || material == null)
                return 0;

            var root = EnsureApronFolder(parent);
            var placed = 0;

            for (var i = 0; i < requests.Count; i++)
            {
                var request = requests[i];
                var span = request.DoorPointXZ - request.StreetPointXZ;
                if (span.sqrMagnitude < 0.25f)
                    continue;

                var centre = request.StreetPointXZ;
                var forwardXZ = span.normalized;
                var y = resolveHeight(centre) + surfaceLiftMeters;

                var go = new GameObject("Apron_Lot_" + request.LotId);
                go.transform.SetParent(root, false);
                // Position on the street point, then turn so the slab's depth runs along the
                // driveway and pitches smoothly to match hillside ground slope.
                go.transform.position = new Vector3(centre.x, y, centre.y);
                go.transform.rotation = ComputeGroundAlignedRotation(centre, forwardXZ, resolveHeight);

                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = apronMesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = material;

                placed++;
            }

            return placed;
        }

        private static Transform EnsureApronFolder(Transform parent)
        {
            var existing = parent.Find(ProceduralRoadNetworkNames.Driveways);
            if (existing != null)
                return existing;

            var folder = new GameObject(ProceduralRoadNetworkNames.Driveways);
            folder.transform.SetParent(parent, false);
            return folder.transform;
        }

        /// <summary>
        ///     Places one apron per DRIVEWAY CROSSING, independent of placed buildings.
        /// </summary>
        /// <remarks>
        ///     <para>
        ///         WHY THIS IS THE SOURCE, NOT LotDrivewayRequest. The first wiring reused the
        ///         driveway-strip requests, which are built from placed buildings' door anchors
        ///         - so with no buildings placed the list is empty and no aprons appear.
        ///         Measured in the bench scene: CityNamedAreas present with 20 children, but
        ///         Lots_folders=0, LotBuildingAnchor_components=0, and the generate step
        ///         reported "driveway meshes=0 aprons=0".
        ///     </para>
        ///     <para>
        ///         The crossing list has no such dependency. It is produced by the lot terrain
        ///         step (CityPrefabResidentialLotBuilder.AddDriveway emits one per driveway from
        ///         the rect it hands to MakeSubZone), which runs whether or not buildings were
        ///         placed, and it is the SAME list the sidewalk mesher dishes the pavement from.
        ///         An apron placed from it therefore cannot disagree with the crossing it serves.
        ///     </para>
        ///     <para>
        ///         Orientation comes from the crossing itself. BoundsXZ is captured already
        ///         expanded OUTWARD across the pavement, so the long axis of that rect runs
        ///         from the lot toward the carriageway and the short axis is the driveway's
        ///         opening - the apron's depth and width respectively.
        ///     </para>
        /// </remarks>
        public static int PlaceApronsAtCrossings(
            Transform parent,
            System.Collections.Generic.IReadOnlyList<Zombera.World.City.SidewalkDrivewayCrossing> crossings,
            System.Func<Vector2, float> resolveHeight,
            Mesh apronMesh,
            Material material,
            float surfaceLiftMeters = 0.05f)
        {
            if (parent == null || crossings == null || crossings.Count == 0)
                return 0;
            if (resolveHeight == null || apronMesh == null || material == null)
                return 0;

            var root = EnsureApronFolder(parent);
            var placed = 0;

            for (var i = 0; i < crossings.Count; i++)
            {
                var crossing = crossings[i];
                var rect = crossing.BoundsXZ;
                if (rect.width < 0.5f || rect.height < 0.5f)
                    continue;

                if (crossing.IsCommercial)
                {
                    var contMesh = BuildContinuousDrivewaySidewalkMesh(
                        crossing, resolveHeight, surfaceLiftMeters: surfaceLiftMeters);
                    if (contMesh != null)
                    {
                        var contGo = new GameObject("CommercialSidewalkCrossing_" + i);
                        contGo.transform.SetParent(root, false);
                        contGo.AddComponent<MeshFilter>().sharedMesh = contMesh;
                        contGo.AddComponent<MeshRenderer>().sharedMaterial = material;
                        placed++;
                        continue;
                    }
                }

                Vector2 centre;
                Vector2 forwardXZ;
                if (crossing.HasStreetEdge)
                {
                    // Place the 3.0 x 2.5 m apron flush against the lot street edge, spanning the
                    // 2.5 m sidewalk band outward instead of drifting with OutwardReachMeters = 8 m.
                    forwardXZ = crossing.OutwardDirXZ;
                    centre = crossing.StreetEdgeCenterXZ + forwardXZ * ApronHalfDepthMeters;
                }
                else
                {
                    var rampAlongX = rect.width >= rect.height;
                    centre = rect.center;
                    forwardXZ = rampAlongX ? Vector2.right : Vector2.up;
                }

                var y = resolveHeight(centre) + surfaceLiftMeters;
                var go = new GameObject("Apron_" + i);
                go.transform.SetParent(root, false);
                go.transform.position = new Vector3(centre.x, y, centre.y);
                go.transform.rotation = ComputeGroundAlignedRotation(centre, forwardXZ, resolveHeight);

                var mf = go.AddComponent<MeshFilter>();
                mf.sharedMesh = apronMesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = material;
                placed++;
            }

            return placed;
        }

        private static Quaternion ComputeGroundAlignedRotation(
            Vector2 centre, Vector2 forwardXZ, System.Func<Vector2, float> resolveHeight)
        {
            var dir = forwardXZ.sqrMagnitude > 1e-6f ? forwardXZ.normalized : Vector2.up;
            var yBack = resolveHeight(centre - dir * ApronHalfDepthMeters);
            var yFront = resolveHeight(centre + dir * ApronHalfDepthMeters);
            var slope = (yFront - yBack) / (ApronHalfDepthMeters * 2f);
            var maxTan = Mathf.Tan(MaxTerrainPitchDegrees * Mathf.Deg2Rad);
            var dy = Mathf.Clamp(slope, -maxTan, maxTan);
            var forward3 = new Vector3(dir.x, dy, dir.y).normalized;
            return Quaternion.LookRotation(forward3, Vector3.up);
        }
    }
}
