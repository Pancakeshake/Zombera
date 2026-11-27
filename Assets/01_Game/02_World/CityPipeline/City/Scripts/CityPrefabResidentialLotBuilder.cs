using System.Collections.Generic;
using UnityEngine;
using Zombera.World.CityPipeline.WorldBuilder;
using Zombera.World.Roads;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Zombera.World.City
{
    /// <summary>
    ///     Static residential lot subdivision and fence placement for city blocks.
    ///     Extracted from <see cref="CityPrefabDistrictBuilder"/>.
    /// </summary>
    internal static partial class CityPrefabResidentialLotBuilder
    {
        public struct Config
        {
            /// <summary>Fallback fence prefab, used when no style rule matches the area's district.</summary>
            public GameObject FencePrefab;

            /// <summary>
            ///     Per-district fence styles AND shades. When set, the fence is resolved PER AREA
            ///     from that area's <see cref="CityDistrictType"/> rather than once for the whole
            ///     city - which is what lets residential take timber or Colorbond while industrial
            ///     takes chain-link, in one pass, each in its own colour.
            /// </summary>
            public CityStreetscapeConfig StreetscapeConfig;

            /// <summary>Working lot side bounds — resolved per area from the district ranges below.</summary>
            public float LotWidthMinMeters;
            public float LotWidthMaxMeters;
            public float LotDepthMinMeters;
            public float LotDepthMaxMeters;

            /// <summary>Per-district lot size ranges (from CityBuildConfig). Single source of truth for lot sizing.</summary>
            public LotSizeRange ResidentialLotSize;
            public LotSizeRange CommercialLotSize;
            public LotSizeRange IndustrialLotSize;
            public LotSizeRange CityCoreLotSize;

            public bool CreateEditorFloorVisuals;
            public float FloorVisualHeight;
            public int Seed;
            public Transform RoadObjectsRoot;
            /// <summary>
            ///     Curved outline polygon from <see cref="CityNamedAreaMarker.OutlineXZ"/>.
            ///     When non-null and ≥3 verts with rounded corners, lots are clipped to this shape.
            /// </summary>
            public IReadOnlyList<Vector2> Outline;
            public bool IsCurved;
            /// <summary>False for CityCore and Commercial — lot fills only, no fences.</summary>
            public bool PlaceFences;
            internal System.Func<Rect, bool> IntersectsBusReservation;
            /// <summary>Fence every lot edge, road-facing sides included (industrial full enclosure).</summary>
            public bool FenceAllEdges;
            /// <summary>District color for lot fill visuals (set per area).</summary>
            public Color DistrictColor;
            /// <summary>Max width:depth ratio before splitting (default 2.5).</summary>
            public float MaxAspectRatio;
            public IReadOnlyList<CityNamedArea> AllAreas;
            /// <summary>
            ///     Optional per-site child filter. When non-null, only these child
            ///     transforms of the areas root are processed — region mode uses it
            ///     to subdivide each city with its own seed in one pass.
            /// </summary>
            public IReadOnlyList<Transform> AreaFilter;
            public RoadNetworkSettings RoadSettings;
            /// <summary>Ground and water around the town, so the lot pass trims and re-homes like the lab.</summary>
            public LandformField Field;
            public LandformField Natural;
            public InlandWaterFootprintPlan Water;
            public byte[] WaterMask;
            public float SeaLevel;
            public (byte[] Sites, byte[] Tiers)? Terrace;
            public int SiteIndex;
            public IReadOnlyList<RoadPolyline> Roads;
            public List<(Vector2 A, Vector2 B)> Rail;
            public Vector2 Center;
            public List<Rect> EdgePlacement;

            /// <summary>Chance (0–1) that an eligible commercial lot becomes a gas station.</summary>
            public float GasStationChance;
        }

        internal struct PopulateArgs
        {
            public List<LotPlacement> Lots;
            public Transform LotsRoot;
            public Rect Block;
            public bool StreetFrontX;
            /// <summary>Panel, shade and end post resolved for THIS area's district.</summary>
            public FenceChoice ResolvedFence;
            public Config Config;
            public HashSet<string> PlacedEdges;
            /// <summary>Always null at stage 21 — a full build has no city road meshes then.</summary>
            public IReadOnlyList<CityRoadMeshQuery.RoadMeshInfo> RoadMeshes;
            /// <summary>District the lots belong to (drives commercial kind assignment).</summary>
            public CityDistrictType DistrictType;
            /// <summary>Area rng — shared with subdivision so kind assignment stays seeded.</summary>
            public System.Random Rng;
        }

        internal struct SubdivideArgs
        {
            public Rect Block;
            public bool StreetFrontX;
            public float LotWidthMin, LotWidthMax;
            public float LotDepthMin, LotDepthMax;
            public System.Random Rng;
            public IReadOnlyList<Vector2> Outline;
            public bool IsCurved;
            public CityBlockCornerMask Corners;
            public float FilletRadius;
        }

        internal struct OversizedSplitArgs
        {
            public List<LotPlacement> Lots;
            public int Index;
            public Rect Block;
            public float MinWidth, MinDepth, MaxWidth, MaxDepth;
            public System.Random Rng;
            public float Snap;
        }

        internal const string DistrictLotsContainerName = "DistrictLots";
#if UNITY_EDITOR
        /// <summary>
        ///     Fallback fence prefab, used only when <c>CityStreetscapeConfig.fencePrefab</c> is null.
        /// </summary>
        /// <remarks>
        ///     Pointed at "Assets/02_Shared/Prefabs/Fences/SM_Fence_A.prefab" until it was
        ///     corrected here - a path that does not exist, so the fallback logged
        ///     "Fence prefab not found" instead of resolving. The config supplies the real
        ///     prefab in practice, so this only ever fired in the already-broken case.
        /// </remarks>
        private const string FencePrefabPath =
            "Assets/02_Shared/Prefabs/Props Library/Fences/SM_Fence_modular_D Variant.prefab";
#endif

        internal struct LotPlacement
        {
            public Rect Bounds;
            public BlockFace? FrontFace;
            public bool IsCornerLot;
            /// <summary>Clipped polygon verts for corner/curved lots (world-space XZ).</summary>
            public List<Vector2> ClippedOutline;
            public bool IsResidentialFrontage;
            public (Vector2 Start, Vector2 End)? FrontageEdge;
            public bool IsCurvedLot;
            /// <summary>
            ///     Sub-divided terrain zones within this lot (driveway, front yard, backyard, etc.).
            ///     Null until <see cref="GenerateDistrictLotTerrain"/> subdivides the lot.
            ///     When non-null, these replace the single Lot_XX fill quad.
            /// </summary>
            public List<LotSubZone> SubZones;

            /// <summary>Block-layout store lots: explicit parking-facing side (skips road-mesh facing).</summary>
            public BlockFace OverrideFace;
            /// <summary>Block-layout store lots: explicit commercial kind (Auto = classify as usual).</summary>
            public CommercialLotKind OverrideKind;
        }

        private sealed class LotPhaseTimings
        {
            public long SubdivideMs;
            public long PopulateMs;
            public long VisualMs;
            public long FacingMs;
        }

#if UNITY_EDITOR
        public static int GenerateResidentialLots(Transform areasRoot, Config config)
        {
            if (areasRoot == null) return 0;

            // The pass plans first, then builds the scene from that plan: the same
            // CityLotFlow sequence the lab build runs, trim and edge blocks included.
            var markers = CollectMarkers(areasRoot, config.AreaFilter);
            var plan = CityLotFlow.PlanTownFromMarkers(markers, new CityLotFlow.TownInput
            {
                Field = config.Field, Natural = config.Natural, Water = config.Water,
                WaterMask = config.WaterMask, SeaLevel = config.SeaLevel, Terrace = config.Terrace,
                SiteIndex = config.SiteIndex, Roads = config.Roads, Rail = config.Rail,
                Center = config.Center, Seed = config.Seed, EdgePlacement = config.EdgePlacement
            });

            var lotsCreated = PopulatePlan(areasRoot, markers, plan, config);
            Debug.Log("[CityPrefabResidentialLotBuilder] Residential lots: " + lotsCreated + ".");
            return lotsCreated;
        }

        private static List<CityNamedAreaMarker> CollectMarkers(Transform areasRoot,
            IReadOnlyList<Transform> areaFilter)
        {
            HashSet<Transform> filter = null;
            if (areaFilter != null)
                filter = new HashSet<Transform>(areaFilter);
            var markers = new List<CityNamedAreaMarker>();
            for (var a = 0; a < areasRoot.childCount; a++)
            {
                var child = areasRoot.GetChild(a);
                if (filter != null && !filter.Contains(child))
                    continue;
                var marker = child.GetComponent<CityNamedAreaMarker>();
                if (marker != null)
                    markers.Add(marker);
            }
            return markers;
        }

        private static int PopulatePlan(Transform areasRoot, IReadOnlyList<CityNamedAreaMarker> markers,
            CityLotFlow.TownLotPlan plan, Config config)
        {
            var byId = new Dictionary<int, CityNamedAreaMarker>();
            for (var i = 0; i < markers.Count; i++)
                byId[markers[i].AreaId] = markers[i];
            var kept = new HashSet<int>();
            var rng = new System.Random(config.Seed);
            var placedEdges = new HashSet<string>();
            var timings = new LotPhaseTimings();
            var lotsCreated = 0;
            for (var i = 0; i < plan.Planned.Count; i++)
            {
                var block = plan.Planned[i].Block;
                var marker = EnsureMarker(areasRoot, byId, block, config);
                marker.Apply(block);
                kept.Add(block.id);
                lotsCreated += PopulateBlock(marker, block, plan.Planned[i].Lots, config, rng,
                    placedEdges, timings);
            }

            // A block the trim or the pad filter removed has no lots left to build.
            for (var i = 0; i < markers.Count; i++)
                if (!kept.Contains(markers[i].AreaId))
                    UnityEngine.Object.DestroyImmediate(markers[i].gameObject);
            return lotsCreated;
        }

        private static CityNamedAreaMarker EnsureMarker(Transform areasRoot,
            IDictionary<int, CityNamedAreaMarker> byId, CityNamedArea block, Config config)
        {
            if (byId.TryGetValue(block.id, out var marker))
                return marker;
            var go = new GameObject("Area_" + block.displayName + "_" + block.id);
            go.transform.SetParent(areasRoot, false);
            go.transform.position = block.WorldCenter(GroundY(config.Field, block.centerXZ,
                areasRoot.position.y));
            marker = go.AddComponent<CityNamedAreaMarker>();
            marker.Apply(block);
            byId[block.id] = marker;
            return marker;
        }

        /// <summary>Graded height under a new edge block, so its lot meshes sit on the ground.</summary>
        private static float GroundY(LandformField field, Vector2 xz, float fallback)
        {
            if (field?.WorldHeights == null)
                return fallback;
            var x = Mathf.Clamp(Mathf.FloorToInt((xz.x - field.OriginXZ.x) / field.CellSize), 0, field.Width - 1);
            var z = Mathf.Clamp(Mathf.FloorToInt((xz.y - field.OriginXZ.y) / field.CellSize), 0, field.Height - 1);
            return field.WorldHeights[field.Index(x, z)];
        }

        private static int PopulateBlock(CityNamedAreaMarker marker, CityNamedArea block,
            IReadOnlyList<CityGroundLot> planned, Config config, System.Random rng,
            HashSet<string> placedEdges, LotPhaseTimings timings)
        {
            var areaTransform = marker.transform;
            // Clear old and legacy containers (no Undo — District Lots is a bulk
            // regenerate step; per-object Undo dominated populate time).
            var existingLots = areaTransform.Find(DistrictLotsContainerName);
            if (existingLots != null) UnityEngine.Object.DestroyImmediate(existingLots.gameObject);
            existingLots = areaTransform.Find("ResidentialLots");
            if (existingLots != null) UnityEngine.Object.DestroyImmediate(existingLots.gameObject);

            var lotsRoot = new GameObject(DistrictLotsContainerName);
            lotsRoot.transform.SetParent(areaTransform, false);
            DisableDistrictFillRenderer(areaTransform);

            // CityCore and Commercial get lot fills only, never fences; industrial encloses
            // the whole district.
            config.PlaceFences = config.PlaceFences
                && block.districtType != CityDistrictType.CityCore
                && block.districtType != CityDistrictType.Commercial;
            config.FenceAllEdges = block.districtType == CityDistrictType.Industrial;
            config.DistrictColor = CityNamedAreaMarker.DistrictColor(block.districtType);
            config.MaxAspectRatio = block.districtType == CityDistrictType.Industrial ? 3f : 2.5f;
            config.Outline = block.outlineXZ;
            config.IsCurved = block.outlineXZ.Length > 4;

            var lotsCreated = 0;
            var populateWatch = System.Diagnostics.Stopwatch.StartNew();
            PopulateResidentialLots(new PopulateArgs
            {
                Lots = ToPlacements(planned), LotsRoot = lotsRoot.transform, Block = block.boundsXZ,
                StreetFrontX = block.boundsXZ.width >= block.boundsXZ.height,
                ResolvedFence = ResolveAreaFence(marker, config), Config = config,
                PlacedEdges = placedEdges, RoadMeshes = null,
                DistrictType = block.districtType, Rng = rng
            }, timings, ref lotsCreated);
            timings.PopulateMs += populateWatch.ElapsedMilliseconds;
            return lotsCreated;
        }

        private static List<LotPlacement> ToPlacements(IReadOnlyList<CityGroundLot> planned)
        {
            var result = new List<LotPlacement>(planned.Count);
            for (var i = 0; i < planned.Count; i++)
            {
                var lot = planned[i];
                var b = lot.Bounds;
                BlockFace? face = null;
                if (!string.IsNullOrEmpty(lot.Face) &&
                    System.Enum.TryParse<BlockFace>(lot.Face, true, out var parsed))
                    face = parsed;
                result.Add(new LotPlacement
                {
                    Bounds = Rect.MinMaxRect(b[0], b[1], b[2], b[3]),
                    FrontFace = face,
                    ClippedOutline = ToVectors(lot.Outline),
                    FrontageEdge = ToEdge(lot.Street),
                    IsResidentialFrontage = lot.Street != null && lot.Street.Length >= 2,
                    OverrideKind = CommercialLotKind.Auto
                });
            }
            return result;
        }

        private static List<Vector2> ToVectors(float[][] points)
        {
            if (points == null || points.Length == 0)
                return null;
            var result = new List<Vector2>(points.Length);
            for (var i = 0; i < points.Length; i++)
                result.Add(new Vector2(points[i][0], points[i][1]));
            return result;
        }

        private static (Vector2 Start, Vector2 End)? ToEdge(float[][] span)
        {
            if (span == null || span.Length < 2 || span[0] == null || span[1] == null)
                return null;
            return (new Vector2(span[0][0], span[0][1]), new Vector2(span[1][0], span[1][1]));
        }

        private static LotSizeRange ResolveLotSizeForDistrict(Config config, CityDistrictType t)
        {
            var range = t switch
            {
                CityDistrictType.Commercial => config.CommercialLotSize,
                CityDistrictType.Industrial => config.IndustrialLotSize,
                CityDistrictType.CityCore   => config.CityCoreLotSize,
                _                           => config.ResidentialLotSize,
            };

            if (range.min > 0f && range.max > 0f)
                return range;

            // Legacy fallback for callers that don't populate the district ranges.
            return t switch
            {
                CityDistrictType.Commercial => new LotSizeRange(28, 56),
                CityDistrictType.Industrial => new LotSizeRange(32, 64),
                CityDistrictType.CityCore   => new LotSizeRange(48, 96),
                _                           => new LotSizeRange(16, 32),
            };
        }

        private static LotSizeRange ResolveNeighborhoodLotSize(Config config, CityDistrictType type, float scale)
        {
            var size = ResolveLotSizeForDistrict(config, type);
            if (scale <= 0f || Mathf.Approximately(scale, 1f))
                return size;

            var min = size.min * Mathf.Max(1f, 1f + (scale - 1f) * 0.5f);
            var max = Mathf.Max(20f, min, size.max * scale);
            return new LotSizeRange(min, max);
        }

        private static bool SupportsDistrictLots(CityDistrictType t) =>
            t is CityDistrictType.Residential or CityDistrictType.Commercial
                or CityDistrictType.Industrial or CityDistrictType.CityCore;

        private static void DisableDistrictFillRenderer(Transform areaTransform)
        {
            var districtFill = areaTransform.Find("DistrictFill");
            if (districtFill == null) return;

            var fillRenderer = districtFill.GetComponent<MeshRenderer>();
            if (fillRenderer != null) fillRenderer.enabled = false;
        }

        /// <summary>
        ///     Computes clipped outline polygons for any lot on a curved block
        ///     whose rect intersects the fillet arc.  Places clipped polygons in
        ///     <see cref="LotPlacement.ClippedOutline"/> and sets IsCurvedLot.
        /// </summary>
        private static void AssignClippedOutlines(List<LotPlacement> lots, IReadOnlyList<Vector2> outline, Rect block)
        {
            // Single-lot curved block: one lot = entire outline shape.
            if (lots.Count == 1)
            {
                var solo = lots[0];
                solo.ClippedOutline = new List<Vector2>(outline);
                solo.Bounds = block;
                solo.IsCurvedLot = true;
                lots[0] = solo;
                return;
            }

            for (var i = 0; i < lots.Count; i++)
            {
                var lot = lots[i];

                // Expand clip rect to block boundary on every side the lot touches.
                var clipRect = ExpandClipRectToBlockEdges(lot.Bounds, block, 0.05f);

                var clipped = new List<Vector2>();
                if (!CityNamedAreaPolygonUtility.TryComputeLotClipPolygon(
                        outline, clipRect, clipped, 4f)) continue;
                if (clipped.Count < 3) continue;

                // Store clipped outline whenever clip area differs from lot rect area.
                var clipArea = CityNamedAreaPolygonUtility.ComputePolygonArea(clipped);
                var rectArea = clipRect.width * clipRect.height;
                if (clipArea < rectArea * 0.99f || clipped.Count > 4)
                {
                    lot.IsCurvedLot = true; // ensures polygon fence + mesh paths
                    lot.IsCornerLot = true;  // size-cap exemption
                    lot.ClippedOutline = clipped;
                    lot.Bounds = CityNamedAreaPolygonUtility.ComputeBounds(clipped);
                }

                lots[i] = lot;
            }
        }

        /// <summary>
        ///     Estimates the fillet radius from the outline by measuring the shortest
        ///     distance from any corner of the bounding rect to the nearest arc vertex.
        /// </summary>
        private static float EstimateFilletRadiusFromOutline(IReadOnlyList<Vector2> outline, Rect block)
        {
            if (outline == null || outline.Count < 5) return 0f;
            var best = float.MaxValue;
            var corners = new Vector2[]
            {
                new(block.xMin, block.yMin), new(block.xMax, block.yMin),
                new(block.xMax, block.yMax), new(block.xMin, block.yMax)
            };
            for (var c = 0; c < corners.Length; c++)
            {
                for (var i = 0; i < outline.Count; i++)
                {
                    var d = Vector2.Distance(corners[c], outline[i]);
                    if (d > 0.5f && d < best) best = d;
                }
            }

            return best < float.MaxValue ? Mathf.Max(2f, best) : 8f;
        }

        /// <summary>
        ///     Expands <paramref name="lot"/> to <paramref name="block"/> boundaries on
        ///     every side the lot touches, so the clip rect captures the full road frontage
        ///     (straight sides) while the curve comes from the outline clip.
        /// </summary>
        private static Rect ExpandClipRectToBlockEdges(Rect lot, Rect block, float snap)
        {
            var r = lot;
            if (Mathf.Abs(lot.xMin - block.xMin) < snap) r.xMin = block.xMin;
            if (Mathf.Abs(lot.xMax - block.xMax) < snap) r.xMax = block.xMax;
            if (Mathf.Abs(lot.yMin - block.yMin) < snap) r.yMin = block.yMin;
            if (Mathf.Abs(lot.yMax - block.yMax) < snap) r.yMax = block.yMax;
            return r;
        }

#endif
    }
}
