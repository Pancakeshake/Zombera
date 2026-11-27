using System;
using System.Collections.Generic;
using UnityEngine;
using Zombera.World.City;

namespace Zombera.World.Roads
{
    [Serializable]
    public sealed class CityStreetFurnitureSettings
    {
        [Min(0f)] public float minSeparationMeters = 4f;
        [Range(0f, 1f)] public float benchDensityPer100Meters = 0.15f;
        [Range(0f, 1f)] public float mailboxDensityPer100Meters = 0.08f;
        [Range(0f, 1f)] public float hydrantDensityPer100Meters = 0.05f;
        [Range(0f, 1f)] public float trashCanDensityPer100Meters = 0.1f;

        public static CityStreetFurnitureSettings FromStreetscape(CityStreetscapeConfig streetscape)
        {
            if (streetscape == null)
                return new CityStreetFurnitureSettings();

            return new CityStreetFurnitureSettings
            {
                minSeparationMeters = streetscape.streetFurnitureMinSeparationMeters,
                benchDensityPer100Meters = streetscape.benchDensityPer100Meters,
                mailboxDensityPer100Meters = streetscape.mailboxDensityPer100Meters,
                hydrantDensityPer100Meters = streetscape.hydrantDensityPer100Meters,
                trashCanDensityPer100Meters = streetscape.trashCanDensityPer100Meters
            };
        }
    }

    public static class CityStreetFurniturePlacer
    {
        private const string ContainerName = "StreetFurniture";

        internal readonly struct PlacementRecord
        {
            public readonly Vector2 Position;
            public readonly float Radius;

            public PlacementRecord(Vector2 position, float radius)
            {
                Position = position;
                Radius = radius;
            }
        }

        /// <summary>One accepted piece of furniture, before the prefab is instantiated.</summary>
        internal readonly struct FurniturePlacement
        {
            internal readonly Vector2 Position;
            internal readonly float YawDeg;

            internal FurniturePlacement(Vector2 position, float yawDeg)
            {
                Position = position;
                YawDeg = yawDeg;
            }
        }

        /// <summary>One decided furniture instance: the live label, per-call index and pose.</summary>
        internal readonly struct FurniturePlan
        {
            internal readonly string Label;
            internal readonly int Index;
            internal readonly Vector2 Position;
            internal readonly float YawDeg;
            internal readonly int RoadIndex; // index into the roads passed to PlanForHub

            internal FurniturePlan(string label, int index, Vector2 position, float yawDeg, int roadIndex)
            {
                Label = label;
                Index = index;
                Position = position;
                YawDeg = yawDeg;
                RoadIndex = roadIndex;
            }
        }

        public static int PlaceForHub(
            Transform networkRoot,
            IReadOnlyList<RoadPolyline> roads,
            Rect boundRect,
            RoadNetworkSettings roadSettings,
            CityStreetscapeConfig streetscape,
            Func<Vector2, float> resolveHeight,
            int layoutSeed,
            StreetPlacementGrid placementGrid = null)
        {
            if (networkRoot == null || roads == null || streetscape == null || resolveHeight == null)
                return 0;
            if (!streetscape.spawnStreetFurniture)
                return 0;

            Clear(networkRoot);
            var container = GetOrCreateContainer(networkRoot);
            var plans = PlanForHub(roads, boundRect, roadSettings, streetscape, layoutSeed, placementGrid,
                label => PrefabFor(label) != null);
            for (var i = 0; i < plans.Count; i++)
            {
                var prefab = PrefabFor(plans[i].Label);
                var point = plans[i].Position;
                var pos = new Vector3(point.x, resolveHeight(point), point.y);
                var instance = UnityEngine.Object.Instantiate(prefab, pos,
                    Quaternion.Euler(0f, plans[i].YawDeg, 0f), container);
                instance.name = plans[i].Label + "_" + plans[i].Index;
                CityGeneratedUndo.RegisterChild(instance, "Place Street Furniture");
            }

            return plans.Count;
        }

        /// <summary>
        ///     The pure decision pass for a hub: consumes the same rng draws and separation records in the
        ///     same order the live instantiation used to, so callers can turn plans into instances (or JSON).
        /// </summary>
        internal static List<FurniturePlan> PlanForHub(
            IReadOnlyList<RoadPolyline> roads,
            Rect boundRect,
            RoadNetworkSettings roadSettings,
            CityStreetscapeConfig streetscape,
            int layoutSeed,
            StreetPlacementGrid placementGrid,
            Func<string, bool> hasPrefab)
        {
            var plans = new List<FurniturePlan>();
            if (roads == null || streetscape == null || hasPrefab == null || !streetscape.spawnStreetFurniture)
                return plans;

            var furnitureSettings = CityStreetFurnitureSettings.FromStreetscape(streetscape);
            var rng = new System.Random(layoutSeed + 55123);
            var records = new List<PlacementRecord>(256);
            for (var r = 0; r < roads.Count; r++)
            {
                var road = roads[r];
                if (road?.pointsXZ == null || road.pointsXZ.Count < 2)
                    continue;

                PlanAlongSidewalk(plans, road, roads, r, boundRect, roadSettings, furnitureSettings, rng,
                    records, -1, placementGrid, hasPrefab);
                PlanAlongSidewalk(plans, road, roads, r, boundRect, roadSettings, furnitureSettings, rng,
                    records, 1, placementGrid, hasPrefab);
            }

            return plans;
        }

        private static GameObject PrefabFor(string label)
        {
            switch (label)
            {
                case "Bench": return CityPlacerPrefabResolver.Bench;
                case "Mailbox": return CityPlacerPrefabResolver.Mailbox;
                case "Hydrant": return CityPlacerPrefabResolver.FireHydrant;
                case "TrashCan": return CityPlacerPrefabResolver.TrashCan;
                default: return null;
            }
        }

        public static void Clear(Transform networkRoot)
        {
            if (networkRoot == null)
                return;

            var container = networkRoot.Find(ContainerName);
            if (container == null)
                return;

            if (Application.isPlaying)
                UnityEngine.Object.Destroy(container.gameObject);
            else
                UnityEngine.Object.DestroyImmediate(container.gameObject);
        }

        private static void PlanAlongSidewalk(
            List<FurniturePlan> plans,
            RoadPolyline road,
            IReadOnlyList<RoadPolyline> roads,
            int roadIndex,
            Rect boundRect,
            RoadNetworkSettings roadSettings,
            CityStreetFurnitureSettings settings,
            System.Random rng,
            List<PlacementRecord> records,
            int sideSign,
            StreetPlacementGrid placementGrid,
            Func<string, bool> hasPrefab)
        {
            var halfRoad = Mathf.Max(0.5f, road.widthMeters) * 0.5f;

            // Offset from the sidewalk the PROCEDURAL builder actually lays down, not the legacy
            // EasyRoads "native sidewalk" width.
            //
            // The old formula mixed the two: it gated on spawnSidewalkMeshes (the native-sidewalk
            // flag) and measured with ResolveSidewalkWidthMeters() = sidewalkWidthMeters = 5 m,
            // while the built slab is only kerbWidthMeters + proceduralSidewalkWidthMeters = 2.4 m
            // wide. Because the result was halfRoad + 3.325 regardless of road width, furniture
            // landed 0.93 m beyond the outer sidewalk edge on a 10 m road, and inside the
            // carriageway on anything narrower than about 6.6 m.
            var hasSidewalk = roadSettings != null && roadSettings.spawnProceduralSidewalkMeshes;
            var sidewalkWidth = hasSidewalk ? Mathf.Max(0.1f, roadSettings.proceduralSidewalkWidthMeters) : 0f;
            var kerbWidth = roadSettings != null ? Mathf.Max(0f, roadSettings.kerbWidthMeters) : 0f;

            var inner = halfRoad + kerbWidth;
            var outer = inner + sidewalkWidth;
            // Sit mid-slab when there is a sidewalk; otherwise just clear of the kerb line, never
            // back over the carriageway.
            var centerOffset = (hasSidewalk ? Mathf.Lerp(inner, outer, 0.5f) : inner + 0.35f) * sideSign;
            var offsetPolyline = RoadMeshBuilder.OffsetPolyline(road.pointsXZ, centerOffset);

            // Benches are modeled with the seat along local X and the facing along local +Z,
            // so rotate them 90° per side to sit alongside the road facing it.
            var benchFacingOffsetDegrees = 90f * sideSign;
            PlanScatterType(plans, roads, roadIndex, offsetPolyline, boundRect, kerbWidth, settings.benchDensityPer100Meters, settings, rng, records, "Bench", benchFacingOffsetDegrees, placementGrid, hasPrefab);
            PlanScatterType(plans, roads, roadIndex, offsetPolyline, boundRect, kerbWidth, settings.mailboxDensityPer100Meters, settings, rng, records, "Mailbox", 0f, placementGrid, hasPrefab);
            PlanScatterType(plans, roads, roadIndex, offsetPolyline, boundRect, kerbWidth, settings.hydrantDensityPer100Meters, settings, rng, records, "Hydrant", 0f, placementGrid, hasPrefab);
            PlanScatterType(plans, roads, roadIndex, offsetPolyline, boundRect, kerbWidth, settings.trashCanDensityPer100Meters, settings, rng, records, "TrashCan", 0f, placementGrid, hasPrefab);
        }

        private static void PlanScatterType(
            List<FurniturePlan> plans,
            IReadOnlyList<RoadPolyline> roads,
            int roadIndex,
            List<Vector2> polyline,
            Rect boundRect,
            float kerbWidth,
            float densityPer100Meters,
            CityStreetFurnitureSettings settings,
            System.Random rng,
            List<PlacementRecord> records,
            string label,
            float facingOffsetDegrees,
            StreetPlacementGrid placementGrid,
            Func<string, bool> hasPrefab)
        {
            // A missing prefab or a zero density skips the type before any draw, as the live early return did.
            if (!hasPrefab(label) || densityPer100Meters <= 0f)
                return;

            // Pure placement maths so the offline checks call the shipped loop instead of transcribing it.
            var placements = PlanSidewalkFurniture(polyline, roads, roadIndex, boundRect, kerbWidth,
                densityPer100Meters, settings.minSeparationMeters, facingOffsetDegrees, records, rng,
                placementGrid);
            for (var i = 0; i < placements.Count; i++)
                plans.Add(new FurniturePlan(label, i, placements[i].Position, placements[i].YawDeg, roadIndex));
        }

        /// <summary>
        ///     One sidewalk line, one prop type: target count, samples, and every rejection in one pure
        ///     method. A sample is discarded when it is inside the bound rect but on ANY road surface other
        ///     than the road being dressed (<c>halfWidth + kerb</c>) — the junction boxes the old offset line
        ///     ran straight through — or when it breaks the shared separation radius.
        /// </summary>
        internal static List<FurniturePlacement> PlanSidewalkFurniture(
            List<Vector2> offsetPolyline,
            IReadOnlyList<RoadPolyline> roads,
            int dressedRoadIndex,
            Rect boundRect,
            float kerbWidth,
            float densityPer100Meters,
            float minSeparationMeters,
            float facingOffsetDegrees,
            List<PlacementRecord> records,
            System.Random rng)
        {
            return PlanSidewalkFurniture(offsetPolyline, roads, dressedRoadIndex, boundRect, kerbWidth,
                densityPer100Meters, minSeparationMeters, facingOffsetDegrees, records, rng, null);
        }

        /// <summary>
        ///     As above, with the layered placement grid. A sample must stand on the SIDEWALK layer,
        ///     clear of a junction / door path / earlier item, and its half-separation disc must be free
        ///     before it is stamped into the occupancy layer. A null grid keeps the legacy road test.
        /// </summary>
        internal static List<FurniturePlacement> PlanSidewalkFurniture(
            List<Vector2> offsetPolyline,
            IReadOnlyList<RoadPolyline> roads,
            int dressedRoadIndex,
            Rect boundRect,
            float kerbWidth,
            float densityPer100Meters,
            float minSeparationMeters,
            float facingOffsetDegrees,
            List<PlacementRecord> records,
            System.Random rng,
            StreetPlacementGrid placementGrid)
        {
            var placements = new List<FurniturePlacement>();
            if (offsetPolyline == null || offsetPolyline.Count < 2 || densityPer100Meters <= 0f)
                return placements;

            var length = PolylineLength(offsetPolyline);
            if (length < 5f)
                return placements;

            var targetCount = ResolveTargetCount(length, densityPer100Meters, rng);
            if (targetCount <= 0)
                return placements;

            var attempts = targetCount * 12;
            for (var a = 0; a < attempts && placements.Count < targetCount; a++)
            {
                var t = (float)rng.NextDouble();
                if (!TrySamplePolyline(offsetPolyline, t, out var point, out var tangent))
                    continue;
                if (!boundRect.Contains(point))
                    continue;
                if (IsWithinOtherRoadSurface(point, roads, dressedRoadIndex, kerbWidth))
                    continue;
                if (placementGrid != null &&
                    !StreetPlacementRules.AllowsCell(placementGrid, point,
                        StreetLayer.Sidewalk, StreetLayer.None, StreetPlacementRules.BlockedStreetFlags))
                    continue;

                if (!PassesSeparation(point, minSeparationMeters, records))
                    continue;
                if (placementGrid != null &&
                    !StreetPlacementRules.Reserve(placementGrid, point,
                        Mathf.Max(0.1f, minSeparationMeters) * 0.5f))
                    continue;

                var yaw = Mathf.Atan2(tangent.x, tangent.y) * Mathf.Rad2Deg + facingOffsetDegrees +
                          (float)(rng.NextDouble() * 20.0 - 10.0);
                placements.Add(new FurniturePlacement(point, yaw));
                records.Add(new PlacementRecord(point, minSeparationMeters));
            }

            return placements;
        }

        /// <summary>
        ///     Stochastic rounding: <c>floor(x)</c> plus one more when a fresh draw falls inside the
        ///     fraction. The old <c>RoundToInt</c> gave a 96 m block <c>round(0.144) = 0</c> benches, i.e.
        ///     nothing at all on a real city grid; this still averages <c>len/100*density</c> over many roads
        ///     but can place a bench on a short one.
        /// </summary>
        internal static int ResolveTargetCount(float lengthMeters, float densityPer100Meters,
            System.Random rng)
        {
            if (lengthMeters <= 0f || densityPer100Meters <= 0f)
                return 0;

            var exact = lengthMeters / 100f * densityPer100Meters;
            var whole = Mathf.FloorToInt(exact);
            return whole + (rng.NextDouble() < exact - whole ? 1 : 0);
        }

        /// <summary>
        ///     True when the point lies inside the carriageway or kerb of any road except the one being
        ///     dressed. Linear on purpose: a road side only samples a handful of targets.
        /// </summary>
        internal static bool IsWithinOtherRoadSurface(Vector2 point, IReadOnlyList<RoadPolyline> roads,
            int dressedRoadIndex, float kerbWidth)
        {
            if (roads == null)
                return false;

            var kerb = Mathf.Max(0f, kerbWidth);
            for (var r = 0; r < roads.Count; r++)
            {
                if (r == dressedRoadIndex)
                    continue;

                var road = roads[r];
                var points = road?.pointsXZ;
                if (points == null || points.Count < 2)
                    continue;

                var clearance = Mathf.Max(1.5f, road.widthMeters * 0.5f) + kerb;
                for (var i = 1; i < points.Count; i++)
                    if (DistanceToSegment(point, points[i - 1], points[i]) < clearance)
                        return true;
            }

            return false;
        }

        private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var t = Vector2.Dot(point - a, ab) / Mathf.Max(0.0001f, Vector2.Dot(ab, ab));
            return Vector2.Distance(point, a + Mathf.Clamp01(t) * ab);
        }

        private static bool PassesSeparation(Vector2 point, float minSeparation, List<PlacementRecord> records)
        {
            var minSepSq = minSeparation * minSeparation;
            for (var i = 0; i < records.Count; i++)
            {
                if ((records[i].Position - point).sqrMagnitude < minSepSq)
                    return false;
            }

            return true;
        }

        private static bool TrySamplePolyline(List<Vector2> polyline, float t, out Vector2 point, out Vector2 tangent)
        {
            point = default;
            tangent = Vector2.right;
            if (polyline == null || polyline.Count < 2)
                return false;

            var total = PolylineLength(polyline);
            var target = Mathf.Clamp01(t) * total;
            var traveled = 0f;
            for (var i = 1; i < polyline.Count; i++)
            {
                var a = polyline[i - 1];
                var b = polyline[i];
                var segLen = Vector2.Distance(a, b);
                if (traveled + segLen >= target)
                {
                    var localT = segLen > 0.001f ? (target - traveled) / segLen : 0f;
                    point = Vector2.Lerp(a, b, localT);
                    tangent = (b - a).normalized;
                    return true;
                }

                traveled += segLen;
            }

            point = polyline[^1];
            tangent = (polyline[^1] - polyline[^2]).normalized;
            return true;
        }

        private static float PolylineLength(List<Vector2> polyline)
        {
            var total = 0f;
            if (polyline == null)
                return total;

            for (var i = 1; i < polyline.Count; i++)
                total += Vector2.Distance(polyline[i - 1], polyline[i]);
            return total;
        }

        private static Transform GetOrCreateContainer(Transform networkRoot)
        {
            var existing = networkRoot.Find(ContainerName);
            if (existing != null)
                return existing;

            var go = new GameObject(ContainerName);
            go.transform.SetParent(networkRoot, false);
            // Clear() destroys the previous container before every pass, so this one owns the undo record
            // for every prop placed into it.
            CityGeneratedUndo.RegisterRoot(go, "Create Street Furniture Container");
            return go.transform;
        }
    }
}