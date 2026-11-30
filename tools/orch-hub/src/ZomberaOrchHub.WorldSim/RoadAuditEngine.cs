// RoadAuditEngine.cs — Pure C# road geometry, terrain-seating, grade, overlap, and
// TrafficLaneGraph topology auditor built directly on Zombera's linked road & traffic code.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Zombera.World.Roads;
using Zombera.World.Traffic;

namespace ZomberaOrchHub.WorldSim
{
    public sealed class RoadFaultDto
    {
        public int Id { get; set; }
        public string Kind { get; set; } = "";
        public string Severity { get; set; } = "warn";
        public float X { get; set; }
        public float Y { get; set; }
        public float Z { get; set; }
        public float DeltaM { get; set; }
        public int RoadId { get; set; }
        public string RoadClass { get; set; } = "";
        public string Detail { get; set; } = "";
    }

    public sealed class RoadAuditReport
    {
        public bool Ok { get; set; } = true;
        public string SeedId { get; set; } = "";
        public float FocusX { get; set; }
        public float FocusZ { get; set; }
        public float RadiusM { get; set; }
        public double ComputeMs { get; set; }
        public int TotalPolylines { get; set; }
        public int TotalSegments { get; set; }
        public int BuriedSegments { get; set; }
        public int FloatingSegments { get; set; }
        public int GradeSpikes { get; set; }
        public int BuildingOverlaps { get; set; }
        public int TotalLanes { get; set; }
        public int OrphanLanes { get; set; }
        public int StrandedLanes { get; set; }
        public int StronglyConnectedComponents { get; set; }
        public int LargestSccLanes { get; set; }
        public int DroppedDuplicateRoads { get; set; }
        public int OversizedClusters { get; set; }
        public float MaxClusterDiameterM { get; set; }
        public float WorstBuriedM { get; set; }
        public float WorstFloatM { get; set; }
        public float MaxGradePct { get; set; }
        public int HealthScore { get; set; }
        public List<RoadFaultDto> Faults { get; set; } = new();
    }

    public static class RoadAuditEngine
    {
        private const float BuriedThresholdM = -0.22f;
        private const float FloatingThresholdM = 0.48f;
        private const float MaxGradeSlope = 0.22f;
        private const float MaxStepJumpM = 0.65f;
        private const float DedupCellM = 14f;

        public static RoadAuditReport Analyze(
            string seedId, LoadedWorldSimScene scene, float focusX, float focusZ, float radiusMeters)
        {
            var sw = Stopwatch.StartNew();
            var radius = radiusMeters <= 10f ? 900f : Math.Clamp(radiusMeters, 150f, 3500f);
            var localRoads = scene.QueryPolylinesNear(focusX, focusZ, radius);
            var bldgGrid = IndexLocalBuildings(scene.Buildings, focusX, focusZ, radius + 40f);

            var rpt = new RoadAuditReport
            {
                SeedId = seedId,
                FocusX = MathF.Round(focusX, 1),
                FocusZ = MathF.Round(focusZ, 1),
                RadiusM = MathF.Round(radius, 0),
                TotalPolylines = localRoads.Count
            };

            var faultBuckets = new Dictionary<(string Kind, long Cell), RoadFaultDto>();
            var r2 = radius * radius;

            for (var i = 0; i < localRoads.Count; i++)
                AuditPolyline(localRoads[i], scene.Terrain, bldgGrid, focusX, focusZ, r2, rpt, faultBuckets);

            var graphRoads = FilterBoundarySlicedContinuations(scene.Polylines, localRoads, focusX, focusZ, radius);
            AuditTrafficGraph(graphRoads, scene.Terrain, rpt, faultBuckets);

            var faults = new List<RoadFaultDto>(faultBuckets.Values);
            faults.Sort((a, b) =>
            {
                var sa = a.Severity == "critical" ? 1 : 0;
                var sb = b.Severity == "critical" ? 1 : 0;
                if (sa != sb) return sb.CompareTo(sa);
                return MathF.Abs(b.DeltaM).CompareTo(MathF.Abs(a.DeltaM));
            });
            if (faults.Count > 80) faults.RemoveRange(80, faults.Count - 80);
            for (var i = 0; i < faults.Count; i++) faults[i].Id = i + 1;

            rpt.Faults = faults;
            rpt.HealthScore = ComputeHealthScore(rpt);
            sw.Stop();
            rpt.ComputeMs = Math.Round(sw.Elapsed.TotalMilliseconds, 2);
            return rpt;
        }

        private static void AuditPolyline(
            RoadPolyline rd, WorldTerrainSampler terrain, Dictionary<long, List<WorldSimBuildingMeta>> bldgGrid,
            float fx, float fz, float r2, RoadAuditReport rpt, Dictionary<(string, long), RoadFaultDto> buckets)
        {
            var pts = rd.pointsXZ;
            if (pts == null || pts.Count < 2) return;
            var profY = rd.profileY;
            var hasProf = profY != null && profY.Count == pts.Count;
            var cls = rd.roadClass.ToString();
            var halfW = MathF.Max(2.2f, rd.widthMeters * 0.45f);

            for (var i = 1; i < pts.Count; i++)
            {
                var a = pts[i - 1];
                var b = pts[i];
                var mx = 0.5f * (a.x + b.x);
                var mz = 0.5f * (a.y + b.y);
                if ((mx - fx) * (mx - fx) + (mz - fz) * (mz - fz) > r2) continue;

                rpt.TotalSegments++;
                var tyA = terrain.Sample(a.x, a.y);
                var tyB = terrain.Sample(b.x, b.y);
                var tyM = terrain.Sample(mx, mz);
                var yA = hasProf ? profY[i - 1] : tyA;
                var yB = hasProf ? profY[i] : tyB;
                var yM = 0.5f * (yA + yB);

                if (hasProf)
                {
                    var delta = yM - tyM;
                    if (delta < BuriedThresholdM)
                    {
                        rpt.BuriedSegments++;
                        if (-delta > rpt.WorstBuriedM) rpt.WorstBuriedM = MathF.Round(-delta, 2);
                        RecordFault(buckets, "buried", delta < -0.65f ? "critical" : "warn", mx, MathF.Max(yM, tyM), mz,
                            delta, rd.id, cls, $"Buried {-delta:F2}m below terrain ({cls} #{rd.id})");
                    }
                    else if (delta > FloatingThresholdM)
                    {
                        rpt.FloatingSegments++;
                        if (delta > rpt.WorstFloatM) rpt.WorstFloatM = MathF.Round(delta, 2);
                        RecordFault(buckets, "floating", delta > 1.25f ? "critical" : "warn", mx, yM, mz,
                            delta, rd.id, cls, $"Floating +{delta:F2}m above terrain ({cls} #{rd.id})");
                    }
                }

                var horiz = MathF.Sqrt((b.x - a.x) * (b.x - a.x) + (b.y - a.y) * (b.y - a.y));
                var dy = MathF.Abs(yB - yA);
                if (horiz > 0.25f)
                {
                    var slope = dy / horiz;
                    var pct = slope * 100f;
                    if (pct > rpt.MaxGradePct) rpt.MaxGradePct = MathF.Round(pct, 1);
                    if (slope > MaxGradeSlope || (horiz < 3.0f && dy > MaxStepJumpM))
                    {
                        rpt.GradeSpikes++;
                        RecordFault(buckets, "grade", (slope > 0.35f || dy > 1.0f) ? "critical" : "warn", mx, MathF.Max(yM, tyM), mz,
                            dy, rd.id, cls, $"Grade spike {pct:F0}% (dY={dy:F2}m over {horiz:F1}m)");
                    }
                }

                CheckBuildingOverlap(bldgGrid, mx, mz, MathF.Max(yM, tyM), halfW, rd.id, cls, rpt, buckets);
            }
        }

        private static void AuditTrafficGraph(
            List<RoadPolyline> localRoads, WorldTerrainSampler terrain,
            RoadAuditReport rpt, Dictionary<(string, long), RoadFaultDto> buckets)
        {
            if (localRoads.Count == 0) return;
            var graph = TrafficLaneGraphBuilder.Build(localRoads, new TrafficLaneGraphSettings
            {
                SplitAtJunctions = true,
                SurfaceHeightMeters = 0f
            });
            rpt.TotalLanes = graph.LaneCount;
            rpt.OrphanLanes = graph.CountOrphanLanes();
            rpt.StrandedLanes = graph.StrandedLaneCount;
            rpt.StronglyConnectedComponents = graph.CountStronglyConnectedComponents();
            rpt.LargestSccLanes = graph.LargestStronglyConnectedComponentLaneCount();
            rpt.DroppedDuplicateRoads = graph.DroppedDuplicateRoadCount;
            rpt.OversizedClusters = graph.OversizedClusterCount;
            rpt.MaxClusterDiameterM = MathF.Round(graph.MaxClusterDiameterMeters, 2);

            if (rpt.OrphanLanes > 0)
            {
                var buf = new int[Math.Min(rpt.OrphanLanes, 64)];
                var written = graph.CopyOrphanLanes(buf);
                for (var i = 0; i < written; i++)
                {
                    var lane = graph.Lanes[buf[i]];
                    var srcRd = (lane.RoadIndex >= 0 && lane.RoadIndex < localRoads.Count) ? localRoads[lane.RoadIndex] : null;
                    var rdId = srcRd != null ? srcRd.id : lane.RoadIndex;
                    var rdCls = srcRd != null ? srcRd.roadClass.ToString() : "Local";
                    var pt = lane.SamplePosition(lane.Length * 0.5f);
                    var gy = terrain.Sample(pt.x, pt.z);
                    RecordFault(buckets, "orphan", "critical", pt.x, gy, pt.z,
                        MathF.Max(1f, lane.Length), rdId, rdCls,
                        $"Orphan lane #{buf[i]} ({lane.Length:F1}m, unreachable from main network)");
                }
            }

            for (var i = 0; i < graph.Lanes.Count; i++)
            {
                var lane = graph.Lanes[i];
                if (lane.Successors != null && lane.Successors.Count > 0) continue;
                var srcRd = (lane.RoadIndex >= 0 && lane.RoadIndex < localRoads.Count) ? localRoads[lane.RoadIndex] : null;
                var rdId = srcRd != null ? srcRd.id : lane.RoadIndex;
                var rdCls = srcRd != null ? srcRd.roadClass.ToString() : "Local";
                var endPos = lane.SamplePosition(lane.Length);
                var gy = terrain.Sample(endPos.x, endPos.z);
                RecordFault(buckets, "stranded", "warn", endPos.x, gy, endPos.z,
                    1.0f, rdId, rdCls,
                    $"Dead-end / stranded lane #{i} end (no forward successor)");
            }
        }

        private static Dictionary<long, List<WorldSimBuildingMeta>> IndexLocalBuildings(
            List<WorldSimBuildingMeta> all, float fx, float fz, float radius)
        {
            var grid = new Dictionary<long, List<WorldSimBuildingMeta>>(256);
            if (all == null) return grid;
            var r2 = radius * radius;
            for (var i = 0; i < all.Count; i++)
            {
                var b = all[i];
                if ((b.X - fx) * (b.X - fx) + (b.Z - fz) * (b.Z - fz) > r2) continue;
                var key = CellKey((int)MathF.Floor(b.X / 32f), (int)MathF.Floor(b.Z / 32f));
                if (!grid.TryGetValue(key, out var list)) { list = new List<WorldSimBuildingMeta>(4); grid[key] = list; }
                list.Add(b);
            }
            return grid;
        }

        private static void CheckBuildingOverlap(
            Dictionary<long, List<WorldSimBuildingMeta>> grid, float rx, float rz, float ry, float halfW,
            int roadId, string cls, RoadAuditReport rpt, Dictionary<(string, long), RoadFaultDto> buckets)
        {
            var gx = (int)MathF.Floor(rx / 32f);
            var gz = (int)MathF.Floor(rz / 32f);
            for (var ox = -1; ox <= 1; ox++)
            for (var oz = -1; oz <= 1; oz++)
            {
                if (!grid.TryGetValue(CellKey(gx + ox, gz + oz), out var list)) continue;
                for (var i = 0; i < list.Count; i++)
                {
                    var b = list[i];
                    var dx = rx - b.X;
                    var dz = rz - b.Z;
                    var cos = MathF.Cos(-b.YawRad);
                    var sin = MathF.Sin(-b.YawRad);
                    var lx = dx * cos - dz * sin;
                    var lz = dx * sin + dz * cos;
                    var penX = (b.Width * 0.5f + halfW * 0.45f) - MathF.Abs(lx);
                    var penZ = (b.Depth * 0.5f + halfW * 0.45f) - MathF.Abs(lz);
                    if (penX > 0.35f && penZ > 0.35f)
                    {
                        var pen = MathF.Min(penX, penZ);
                        rpt.BuildingOverlaps++;
                        RecordFault(buckets, "overlap", pen > 1.2f ? "critical" : "warn", rx, ry, rz,
                            pen, roadId, cls, $"Road #{roadId} clips {b.Use} #{b.BuildingIdx} by {pen:F1}m");
                        return;
                    }
                }
            }
        }

        private static void RecordFault(
            Dictionary<(string, long), RoadFaultDto> buckets, string kind, string sev,
            float x, float y, float z, float deltaM, int roadId, string cls, string detail)
        {
            var key = (kind, CellKey((int)MathF.Floor(x / DedupCellM), (int)MathF.Floor(z / DedupCellM)));
            if (buckets.TryGetValue(key, out var existing) && MathF.Abs(existing.DeltaM) >= MathF.Abs(deltaM))
                return;
            buckets[key] = new RoadFaultDto
            {
                Kind = kind, Severity = sev,
                X = MathF.Round(x, 2), Y = MathF.Round(y, 2), Z = MathF.Round(z, 2),
                DeltaM = MathF.Round(deltaM, 2), RoadId = roadId, RoadClass = cls, Detail = detail
            };
        }

        private static int ComputeHealthScore(RoadAuditReport r)
        {
            if (r.TotalSegments == 0) return 0;
            var seg = (float)Math.Max(1, r.TotalSegments);
            var lanes = (float)Math.Max(1, r.TotalLanes);
            var pen = 0f;
            pen += MathF.Min(35f, (r.BuriedSegments / seg) * 180f);
            pen += MathF.Min(25f, (r.FloatingSegments / seg) * 160f);
            pen += MathF.Min(15f, (r.GradeSpikes / seg) * 200f);
            pen += MathF.Min(20f, (r.OrphanLanes / lanes) * 140f);
            pen += MathF.Min(15f, r.BuildingOverlaps * 1.5f);
            return Math.Clamp((int)MathF.Round(100f - pen), 0, 100);
        }

        private static List<RoadPolyline> FilterBoundarySlicedContinuations(
            List<RoadPolyline> allRoads, List<RoadPolyline> localRoads, float fx, float fz, float radius)
        {
            if (allRoads == null || allRoads.Count <= localRoads.Count || localRoads.Count < 4) return localRoads;
            var globalComp = ComputeEndpointComponentRoots(allRoads);
            var localComp = ComputeEndpointComponentRoots(localRoads);
            var focusPt = new Vector2(fx, fz);
            var mainLocal = FindFocusMainRoadIdx(localRoads, focusPt);
            var mainGlobal = FindFocusMainRoadIdx(allRoads, focusPt);
            if (mainLocal < 0 || mainGlobal < 0) return localRoads;

            var mainLocalRoot = localComp[mainLocal];
            var mainGlobalRoot = globalComp[mainGlobal];
            var globalIdxByRef = new Dictionary<RoadPolyline, int>(allRoads.Count);
            for (var i = 0; i < allRoads.Count; i++) globalIdxByRef[allRoads[i]] = i;

            var kept = new List<RoadPolyline>(localRoads.Count);
            var rimDist = MathF.Max(60f, radius - 35f);
            for (var i = 0; i < localRoads.Count; i++)
            {
                var rd = localRoads[i];
                if (localComp[i] == mainLocalRoot) { kept.Add(rd); continue; }
                var inMainGlobal = globalIdxByRef.TryGetValue(rd, out var gi) && globalComp[gi] == mainGlobalRoot;
                if (inMainGlobal && RoadReachesAuditRim(rd, focusPt, rimDist)) continue;
                kept.Add(rd);
            }
            return kept.Count > 0 ? kept : localRoads;
        }

        private static int[] ComputeEndpointComponentRoots(List<RoadPolyline> roads)
        {
            var n = roads.Count;
            var parent = new int[n];
            for (var i = 0; i < n; i++) parent[i] = i;
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            void Union(int a, int b) { a = Find(a); b = Find(b); if (a != b) parent[b] = a; }

            var cellOwner = new Dictionary<long, int>(n * 2);
            for (var i = 0; i < n; i++)
            {
                var pts = roads[i].pointsXZ;
                if (pts == null || pts.Count < 2) continue;
                LinkEndpoint(pts[0], i, cellOwner, Union);
                LinkEndpoint(pts[^1], i, cellOwner, Union);
            }
            for (var i = 0; i < n; i++) parent[i] = Find(i);
            return parent;
        }

        private static void LinkEndpoint(Vector2 p, int idx, Dictionary<long, int> owner, Action<int, int> union)
        {
            var gx = (int)MathF.Round(p.x / 2.2f);
            var gz = (int)MathF.Round(p.y / 2.2f);
            var key = CellKey(gx, gz);
            if (owner.TryGetValue(key, out var first)) union(first, idx);
            else owner[key] = idx;
        }

        private static int FindFocusMainRoadIdx(List<RoadPolyline> roads, Vector2 focus)
        {
            var best = -1; var bestD2 = float.MaxValue;
            for (var i = 0; i < roads.Count; i++)
            {
                var pts = roads[i].pointsXZ;
                if (pts == null || pts.Count < 2) continue;
                var d2 = (pts[pts.Count / 2] - focus).sqrMagnitude;
                if (d2 < bestD2) { bestD2 = d2; best = i; }
            }
            return best;
        }

        private static bool RoadReachesAuditRim(RoadPolyline rd, Vector2 focus, float rimDist)
        {
            var pts = rd.pointsXZ;
            if (pts == null || pts.Count < 2) return false;
            var r2 = rimDist * rimDist;
            return (pts[0] - focus).sqrMagnitude >= r2 || (pts[^1] - focus).sqrMagnitude >= r2;
        }

        private static long CellKey(int gx, int gz) => ((long)gx << 32) | (uint)gz;
    }
}
