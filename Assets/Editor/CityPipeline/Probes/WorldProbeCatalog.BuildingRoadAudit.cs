#if UNITY_EDITOR
// WorldProbeCatalog.BuildingRoadAudit.cs
// IS A PLACED BUILDING ACTUALLY ON THE ROAD?
//
// THE REPORTED SYMPTOM. Buildings appear to be standing on the carriageway in the finished bench city.
//
// WHY THE EXISTING DIAGNOSTICS CANNOT ANSWER IT. There are two containment guards in the placement code and
// neither one reports a building that lands on a road:
//
//   1. CityPrefabRoadNetworkBuilder.Buildings.cs PlaceGridBuildings() DOES add a
//      CityPipelineFailureMarkers entry when FitsInsideOutline fails - but that whole method is the FALLBACK
//      path, taken only when an area has no DistrictLots child. A generated district HAS lots, so it never runs.
//   2. The path a generated district actually takes, CityDistrictLotPlacement.PlaceCandidate, only tests the
//      building against (a) its lot's RECT and (b) its lot's POLYGON - and the polygon half is skipped outright
//      when lot.Polygon is null. When either fails the instance is DestroyImmediate'd with NO marker at all.
//      TryPlaceCandidateFillExact, which is the commercial store-lot path, runs neither test.
//
//   So "no failure markers" is the EXPECTED reading whether or not anything is wrong, and an empty marker list
//   is not evidence. This probe measures the geometry instead.
//
// WHAT IT MEASURES, and the one number that splits the two causes. For every placed building and every lot it
// measures the distance from the footprint to the nearest road CENTRELINE and subtracts that road's own
// carriageway half width. The result is a CLEARANCE: negative means the footprint is inside the carriageway.
//
//   The decisive split is then a cross-tab, not a total. A building on a carriageway either
//     (a) sits inside a lot rect that is ITSELF over a carriageway -> the lot RECORD is wrong, and the
//         validator is faithfully accepting a bad lot. Fix lot generation, not the validator.
//     (b) sits inside a lot rect that is CLEAN -> placement escaped a correct lot, so the containment test is
//         being skipped or defeated (the fill-exact path runs no test at all).
//     (c) sits inside NO lot rect of its area -> the building was never associated with a lot, which is the
//         grid-fallback path and is a different bug again.
//
//   Those three want three different fixes, which is why the probe reports them separately rather than one count.
//
// BUDGET. <sampleBudget> is the number of BUILDINGS examined; lots share the same cap. Sampling is refused
// loudly rather than truncated: the report says how many were skipped. Corridor culling is a branch-and-bound
// on the cheap rect-to-rect separation, so a building only pays for the segments of roads that could be nearer
// than the best already found.

using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Zombera.World.City;
using Zombera.World.Roads;

namespace Zombera.Editor
{
    /// <summary>Registered, budget-bounded world probes.</summary>
    public static partial class WorldProbeCatalog
    {
        public const string BuildingRoadAuditProbe = "building-road-audit";

        /// <summary>Buildings examined one at a time. Each one is a whole house of renderers.</summary>
        private const int DefaultBuildingRoadBudget = 4000;

        /// <summary>Offenders listed in full, worst penetration first.</summary>
        private const int MaxBuildingRoadOffenders = 40;

        /// <summary>
        ///     Minimum carriageway half width, mirroring
        ///     <c>RoadNetworkSettings.ResolveCarriagewayHalfWidthMeters</c>'s own floor.
        /// </summary>
        private const float BuildingRoadMinHalfWidth = 1.5f;

        /// <summary>Containment tolerance, mirroring the validator's <c>FitsWithinLotWithTolerance</c> call.</summary>
        private const float BuildingRoadLotTolerance = 0.1f;

        /// <summary>
        ///     Container names repeated as literals rather than referencing
        ///     <c>CityPrefabResidentialLotBuilder.DistrictLotsContainerName</c> /
        ///     <c>CityDistrictLotPlacement.PlacedBuildingsContainerName</c>: both owning types are <c>internal</c>
        ///     to <c>Zombera.World.City</c> and an editor probe cannot see them. A rename therefore reports
        ///     "found 0 containers" and names what it looked for - a loud failure, not a silent zero.
        /// </summary>
        private const string BuildingRoadAreasRootName = "CityNamedAreas";
        private const string BuildingRoadLotsName = "DistrictLots";
        private const string BuildingRoadBuildingsName = "PlacedBuildings";

        // ---------------------------------------------------------------- model

        /// <summary>One road's carriageway corridor, precomputed from its polyline and its own width.</summary>
        private sealed class RoadCorridor
        {
            public int Id;
            public RoadClass Class;
            public float WidthMeters;
            public float HalfWidthMeters;
            public List<Vector2> Points;
            public Rect BoundsXZ;
        }

        /// <summary>The result of asking which carriageway a rect is nearest to.</summary>
        private struct RoadHit
        {
            public int CorridorIndex;
            public float Distance;
            /// <summary>Distance minus the corridor's half width. Negative means inside the carriageway.</summary>
            public float Clearance;
        }

        /// <summary>One lot's rect, its polygon and whether the rect overlaps a carriageway.</summary>
        private sealed class LotFacts
        {
            public Transform Owner;
            public Rect Rect;
            public IReadOnlyList<Vector2> Polygon;
            /// <summary>Vertices in the lot's fill mesh. 4 means the record is a plain rectangle.</summary>
            public int PolygonVertexCount;
            /// <summary>
            ///     True when the polygon IS the rect. The validator's polygon test is then arithmetically the
            ///     same test as its rect test, so it cannot reject anything the rect test accepted - which is
            ///     exactly the case a corner fillet needs it to catch.
            /// </summary>
            public bool PolygonIsRect;
            public bool RectOnRoad;
        }

        /// <summary>One building, its footprint, and the verdict this probe exists to produce.</summary>
        private sealed class BuildingFacts
        {
            public Transform Owner;
            public string Area;
            public Rect Footprint;
            public RoadHit Hit;
            public bool OnRoad;
            /// <summary>0 = clean lot or no lot, 1 = clean lot, 2 = lot that is itself on a carriageway.</summary>
            public int LotVerdict;
            /// <summary>Set only when <see cref="LotVerdict" /> is 2 - the lot record the fix belongs in.</summary>
            public Rect ContainingLotRect;
            /// <summary>The containing lot's mesh vertex count, and whether that polygon is just its rect.</summary>
            public int ContainingLotPolygonVerts;
            public bool ContainingLotPolygonIsRect;
            /// <summary>The containing lot's polygon, so the validator's own test can be replayed against it.</summary>
            public IReadOnlyList<Vector2> ContainingLotPolygon;
            public string ContainingLotName;
            /// <summary>
            ///     The instance's local scale. <c>TryPlaceCandidateFillExact</c> SCALES the instance on XZ to
            ///     match its slot rect, and that is the one placement path which runs no containment test at
            ///     all - so a non-unit scale here is the fingerprint of the untested path.
            /// </summary>
            public Vector3 LocalScale;
            public float PenetrationMeters;
        }

        // ---------------------------------------------------------------- entry

        private static EditorJobResult RunBuildingRoadAudit(int sampleBudget)
        {
            var builder = Object.FindFirstObjectByType<CityPrefabRoadNetworkBuilder>(
                FindObjectsInactive.Include);
            if (builder == null)
            {
                return EditorJobResult.Failure(
                    "no CityPrefabRoadNetworkBuilder in the open scene(s) - open the bench city first.");
            }

            var corridors = BuildCorridors(builder.CachedPolylines);
            if (corridors.Count == 0)
            {
                return EditorJobResult.Failure(
                    "builder.CachedPolylines is empty - run the Roads stage before this probe.");
            }

            var areasRoot = builder.transform.Find(BuildingRoadAreasRootName);
            if (areasRoot == null)
            {
                return EditorJobResult.Failure(
                    "no '" + BuildingRoadAreasRootName + "' under '" + builder.transform.name + "'.");
            }

            var budget = Mathf.Max(16, sampleBudget);
            var lots = CollectLotFacts(areasRoot, corridors, budget, out var lotsSkipped);
            var buildings = CollectBuildingFacts(areasRoot, corridors, lots, budget, out var buildingsSkipped);
            if (buildings.Count == 0 && lots.Count == 0)
            {
                return EditorJobResult.Failure(
                    "found no '" + BuildingRoadLotsName + "' or '" + BuildingRoadBuildingsName +
                    "' content under '" + BuildingRoadAreasRootName + "'. Expected " +
                    BuildingRoadAreasRootName + "/<Area_*>/" + BuildingRoadLotsName + " and .../" +
                    BuildingRoadBuildingsName + " from the district-lots and place-buildings stages.");
            }

            return EditorJobResult.Success(
                ComposeBuildingRoadReport(builder, corridors, lots, buildings, budget, lotsSkipped,
                    buildingsSkipped));
        }

        // ---------------------------------------------------------------- corridors

        private static List<RoadCorridor> BuildCorridors(IReadOnlyList<RoadPolyline> polylines)
        {
            var corridors = new List<RoadCorridor>();
            if (polylines == null) return corridors;

            for (var i = 0; i < polylines.Count; i++)
            {
                var line = polylines[i];
                if (line?.pointsXZ == null || line.pointsXZ.Count < 2) continue;

                corridors.Add(new RoadCorridor
                {
                    Id = line.id,
                    Class = line.roadClass,
                    WidthMeters = line.widthMeters,
                    HalfWidthMeters = Mathf.Max(BuildingRoadMinHalfWidth, line.widthMeters * 0.5f),
                    Points = line.pointsXZ,
                    BoundsXZ = line.BoundsXZ
                });
            }

            return corridors;
        }

        /// <summary>
        ///     Nearest carriageway to <paramref name="rect"/>, measured to the CENTRELINE. Culling is a
        ///     branch-and-bound: the rect-to-bounds separation is a lower bound on the true distance, so a
        ///     corridor is only walked once it can still beat the best found so far.
        /// </summary>
        private static RoadHit NearestCorridor(List<RoadCorridor> corridors, Rect rect)
        {
            var hit = new RoadHit { CorridorIndex = -1, Distance = float.MaxValue, Clearance = float.MaxValue };
            for (var c = 0; c < corridors.Count; c++)
            {
                var corridor = corridors[c];
                if (RectSeparation(rect, corridor.BoundsXZ) >= hit.Distance) continue;

                var distance = DistancePolylineToRect(corridor.Points, rect);
                if (distance >= hit.Distance) continue;

                hit.CorridorIndex = c;
                hit.Distance = distance;
                hit.Clearance = distance - corridor.HalfWidthMeters;
            }

            return hit;
        }

        /// <summary>Distance between two axis-aligned rects; zero when they overlap.</summary>
        private static float RectSeparation(Rect a, Rect b)
        {
            var dx = Mathf.Max(0f, Mathf.Max(a.xMin - b.xMax, b.xMin - a.xMax));
            var dz = Mathf.Max(0f, Mathf.Max(a.yMin - b.yMax, b.yMin - a.yMax));
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private static float DistancePolylineToRect(List<Vector2> points, Rect rect)
        {
            var best = float.MaxValue;
            for (var i = 0; i < points.Count - 1; i++)
            {
                var distance = DistanceSegmentToRect(points[i], points[i + 1], rect);
                if (distance <= 0f) return 0f;
                if (distance < best) best = distance;
            }

            return best;
        }

        /// <summary>
        ///     Exact minimum distance from a segment to an axis-aligned rect. Rects and segments are both
        ///     convex, so the minimum is attained either with the segment's interior inside the rect or at an
        ///     edge/endpoint pair - which the four edge tests cover.
        /// </summary>
        private static float DistanceSegmentToRect(Vector2 a, Vector2 b, Rect rect)
        {
            if (rect.Contains(a) || rect.Contains(b)) return 0f;

            var bl = new Vector2(rect.xMin, rect.yMin);
            var br = new Vector2(rect.xMax, rect.yMin);
            var tr = new Vector2(rect.xMax, rect.yMax);
            var tl = new Vector2(rect.xMin, rect.yMax);

            var best = DistanceSegmentToSegment(a, b, bl, br);
            best = Mathf.Min(best, DistanceSegmentToSegment(a, b, br, tr));
            best = Mathf.Min(best, DistanceSegmentToSegment(a, b, tr, tl));
            return Mathf.Min(best, DistanceSegmentToSegment(a, b, tl, bl));
        }

        private static float DistanceSegmentToSegment(Vector2 p1, Vector2 p2, Vector2 p3, Vector2 p4)
        {
            if (SegmentsIntersect(p1, p2, p3, p4)) return 0f;

            var best = DistancePointToSegment(p1, p3, p4);
            best = Mathf.Min(best, DistancePointToSegment(p2, p3, p4));
            best = Mathf.Min(best, DistancePointToSegment(p3, p1, p2));
            return Mathf.Min(best, DistancePointToSegment(p4, p1, p2));
        }

        private static float DistancePointToSegment(Vector2 point, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            var lengthSq = ab.sqrMagnitude;
            if (lengthSq <= 1e-9f) return Vector2.Distance(point, a);

            var t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / lengthSq);
            return Vector2.Distance(point, a + ab * t);
        }

        private static bool SegmentsIntersect(Vector2 p1, Vector2 p2, Vector2 p3, Vector2 p4)
        {
            var d1 = Cross(p3, p4, p1);
            var d2 = Cross(p3, p4, p2);
            var d3 = Cross(p1, p2, p3);
            var d4 = Cross(p1, p2, p4);
            return ((d1 > 0f && d2 < 0f) || (d1 < 0f && d2 > 0f)) &&
                   ((d3 > 0f && d4 < 0f) || (d3 < 0f && d4 > 0f));
        }

        private static float Cross(Vector2 a, Vector2 b, Vector2 point) =>
            (b.x - a.x) * (point.y - a.y) - (b.y - a.y) * (point.x - a.x);

        // ---------------------------------------------------------------- collection

        /// <summary>
        ///     Every lot under the areas root, with its rect and polygon rebuilt EXACTLY as the validator
        ///     rebuilds them: rect from <c>sharedMesh.bounds</c> plus the transform position, polygon from the
        ///     raw mesh vertices plus the transform position. Reproduced here rather than called, because the
        ///     owning methods are internal - and reproduced faithfully, because a probe that measured a
        ///     different rect would answer a different question.
        /// </summary>
        private static List<LotFacts> CollectLotFacts(
            Transform areasRoot, List<RoadCorridor> corridors, int budget, out int skipped)
        {
            var lots = new List<LotFacts>();
            skipped = 0;
            for (var a = 0; a < areasRoot.childCount; a++)
            {
                var container = areasRoot.GetChild(a).Find(BuildingRoadLotsName);
                if (container == null) continue;

                for (var l = 0; l < container.childCount; l++)
                {
                    if (lots.Count >= budget)
                    {
                        skipped += container.childCount - l;
                        break;
                    }

                    var facts = MeasureLot(container.GetChild(l), corridors);
                    if (facts != null) lots.Add(facts);
                }
            }

            return lots;
        }

        private static LotFacts MeasureLot(Transform lot, List<RoadCorridor> corridors)
        {
            var filter = lot.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) return null;

            var mesh = filter.sharedMesh;
            var bounds = mesh.bounds;
            if (bounds.size.x <= 0f || bounds.size.z <= 0f) return null;

            var position = lot.position;
            var rect = Rect.MinMaxRect(
                position.x + bounds.min.x, position.z + bounds.min.z,
                position.x + bounds.max.x, position.z + bounds.max.z);

            var vertices = mesh.vertices;
            List<Vector2> polygon = null;
            if (vertices != null && vertices.Length >= 4)
            {
                polygon = new List<Vector2>(vertices.Length);
                for (var v = 0; v < vertices.Length; v++)
                    polygon.Add(new Vector2(position.x + vertices[v].x, position.z + vertices[v].z));
            }

            var hit = NearestCorridor(corridors, rect);
            return new LotFacts
            {
                Owner = lot,
                Rect = rect,
                Polygon = polygon,
                PolygonVertexCount = polygon != null ? polygon.Count : 0,
                PolygonIsRect = PolygonMatchesRect(polygon, rect),
                RectOnRoad = hit.CorridorIndex >= 0 && hit.Clearance < 0f
            };
        }

        /// <summary>
        ///     Mirror of <c>CityNamedAreaPolygonUtility.IsRectPolygon</c>, repeated because the answer is needed
        ///     as a field on the lot record rather than as a one-off test.
        /// </summary>
        private static bool PolygonMatchesRect(IReadOnlyList<Vector2> polygon, Rect rect)
        {
            if (polygon == null || polygon.Count != 4) return false;

            const float snap = 0.05f;
            var hasMinX = false;
            var hasMaxX = false;
            var hasMinY = false;
            var hasMaxY = false;
            for (var i = 0; i < polygon.Count; i++)
            {
                var point = polygon[i];
                if (Mathf.Abs(point.x - rect.xMin) < snap) hasMinX = true;
                if (Mathf.Abs(point.x - rect.xMax) < snap) hasMaxX = true;
                if (Mathf.Abs(point.y - rect.yMin) < snap) hasMinY = true;
                if (Mathf.Abs(point.y - rect.yMax) < snap) hasMaxY = true;
            }

            return hasMinX && hasMaxX && hasMinY && hasMaxY;
        }

        private static List<BuildingFacts> CollectBuildingFacts(
            Transform areasRoot, List<RoadCorridor> corridors, List<LotFacts> lots, int budget,
            out int skipped)
        {
            var buildings = new List<BuildingFacts>();
            skipped = 0;
            for (var a = 0; a < areasRoot.childCount; a++)
            {
                var area = areasRoot.GetChild(a);
                var container = area.Find(BuildingRoadBuildingsName);
                if (container == null) continue;

                var areaLots = LotsOfArea(lots, area);
                for (var b = 0; b < container.childCount; b++)
                {
                    if (buildings.Count >= budget)
                    {
                        skipped += container.childCount - b;
                        break;
                    }

                    var facts = MeasureBuilding(container.GetChild(b), area.name, corridors, areaLots);
                    if (facts != null) buildings.Add(facts);
                }
            }

            return buildings;
        }

        private static List<LotFacts> LotsOfArea(List<LotFacts> lots, Transform area)
        {
            var matches = new List<LotFacts>();
            for (var i = 0; i < lots.Count; i++)
            {
                if (lots[i].Owner != null && lots[i].Owner.IsChildOf(area)) matches.Add(lots[i]);
            }

            return matches;
        }

        private static BuildingFacts MeasureBuilding(
            Transform building, string areaName, List<RoadCorridor> corridors, List<LotFacts> areaLots)
        {
            if (!CityBuildingPrefabFootprintUtility.TryMeasureWorldBoundsXZ(building.gameObject,
                    out var footprint))
            {
                return null;
            }

            var hit = NearestCorridor(corridors, footprint);
            var onRoad = hit.CorridorIndex >= 0 && hit.Clearance < 0f;
            var facts = new BuildingFacts
            {
                Owner = building,
                Area = areaName,
                Footprint = footprint,
                Hit = hit,
                OnRoad = onRoad,
                LocalScale = building.localScale,
                PenetrationMeters = onRoad ? -hit.Clearance : 0f
            };
            facts.LotVerdict = ClassifyLotMembership(facts, areaLots);
            return facts;
        }

        /// <summary>
        ///     Which of the three fixes this building needs. 2 = it is inside a lot rect that is itself over a
        ///     carriageway (the lot RECORD is wrong); 1 = it is inside a clean lot but still on a carriageway
        ///     (placement escaped a correct lot); 0 = it is inside no lot rect of its area at all.
        /// </summary>
        private static int ClassifyLotMembership(BuildingFacts facts, List<LotFacts> areaLots)
        {
            var insideAny = false;
            for (var i = 0; i < areaLots.Count; i++)
            {
                if (!ContainsWithTolerance(areaLots[i].Rect, facts.Footprint, BuildingRoadLotTolerance))
                    continue;

                insideAny = true;
                if (!areaLots[i].RectOnRoad) continue;

                facts.ContainingLotRect = areaLots[i].Rect;
                facts.ContainingLotPolygonVerts = areaLots[i].PolygonVertexCount;
                facts.ContainingLotPolygonIsRect = areaLots[i].PolygonIsRect;
                facts.ContainingLotPolygon = areaLots[i].Polygon;
                facts.ContainingLotName = areaLots[i].Owner != null ? areaLots[i].Owner.name : "(null)";
                return 2;
            }

            return insideAny ? 1 : 0;
        }

        private static bool ContainsWithTolerance(Rect outer, Rect inner, float tolerance)
        {
            return inner.xMin >= outer.xMin - tolerance &&
                   inner.xMax <= outer.xMax + tolerance &&
                   inner.yMin >= outer.yMin - tolerance &&
                   inner.yMax <= outer.yMax + tolerance;
        }
    }
}
#endif
