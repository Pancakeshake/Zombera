// Fit earth-supported coastal carriageways where a low approach ends inside the tidal floodplain.
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using Godot;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotWorldSceneData
    {
        private ulong _coastalGradeHash;
        internal readonly List<RoadCrossing> CoastalCauseways = new();

        internal static void AppendCoastalGrade(IncrementalHash hash, LoadedWorldSimScene scene)
        {
            if (scene != null && TryGetLiveData(scene, out var data) && data._coastalGradeHash != 0)
                hash.AppendData(BitConverter.GetBytes(data._coastalGradeHash));
        }

        private void FitCoastalCauseways(LoadedWorldSimScene scene, GodotInlandWater water, List<RoadCrossing> failures)
        {
            if (failures.Count == 0) return;
            var flooded = new Dictionary<Vector2I,float>();
            var roads = new HashSet<RoadPolyline>();
            var seen = new HashSet<RoadPolyline>();
            foreach (var span in failures)
            {
                var center = span.Start.Lerp(span.End,.5f);
                var queue = new Queue<RoadPolyline>();
                foreach (var road in scene.QueryPolylinesNear(center.X,center.Y,95f))
                    if (road.id == span.RoadId) queue.Enqueue(road);
                while (queue.TryDequeue(out var road))
                    if (seen.Add(road)) CollectFloodedRoad(scene,water,road,queue,flooded);
                CoastalCauseways.Add(span);
            }
            var design = new Dictionary<int,float>();
            foreach (var station in flooded) SpreadGrade(station.Key,station.Value,design);
            // Include side streets sharing the embankment, with one common elevation at junctions.
            foreach (var span in failures) AddNearbyRoads(scene, span.Start, roads);
            foreach (var road in seen)
            {
                AddNearbyRoads(scene, Xz(road.pointsXZ[0]), roads);
                AddNearbyRoads(scene, Xz(road.pointsXZ[^1]), roads);
            }
            var floors = new Dictionary<int,float>();
            foreach (var road in roads) FitRoadEarthwork(road,scene.Terrain,design,floors);
            var original = scene.Terrain;
            scene.Terrain = original.WithRaisedCells(floors);
            foreach (var road in roads) RegradeTrafficProfile(road,original,scene.Terrain);
            StampCoastalGrade(floors);
        }

        private static Vector2 Xz(UnityEngine.Vector2 point) => new(point.x,point.y);

        private static void AddNearbyRoads(LoadedWorldSimScene scene, Vector2 center, HashSet<RoadPolyline> roads)
        {
            foreach (var road in scene.QueryPolylinesNear(center.X,center.Y,620f)) roads.Add(road);
        }

        private Vector2I CoastalCell(Vector2 p) => new(Mathf.FloorToInt((p.X-OriginX)/Cell),Mathf.FloorToInt((p.Y-OriginZ)/Cell));
        private Vector2 CoastalPoint(int x,int z) => new(OriginX+(x+.5f)*Cell,OriginZ+(z+.5f)*Cell);

        private void CollectFloodedRoad(LoadedWorldSimScene scene, GodotInlandWater water, RoadPolyline road,
            Queue<RoadPolyline> queue, Dictionary<Vector2I,float> flooded)
        {
            var points = road.pointsXZ;
            for (int i=1;i<points.Count;i++)
            {
                var a = Xz(points[i-1]); var b = Xz(points[i]);
                int steps = Math.Max(1,Mathf.CeilToInt(a.DistanceTo(b)/4f));
                for (int k=0;k<=steps;k++)
                {
                    var p = a.Lerp(b,k/(float)steps);
                    float level = CoastalWater(p,water,scene.Terrain);
                    if (level < scene.Terrain.Sample(p.X,p.Y)-.15f) continue;
                    var cell = CoastalCell(p);
                    flooded[cell] = MathF.Max(flooded.GetValueOrDefault(cell,float.NegativeInfinity), level+.72f);
                }
            }
            FollowSubmergedJunction(scene,water,Xz(points[0]),queue);
            FollowSubmergedJunction(scene,water,Xz(points[^1]),queue);
        }

        private void FollowSubmergedJunction(LoadedWorldSimScene scene, GodotInlandWater water, Vector2 end, Queue<RoadPolyline> queue)
        {
            foreach (var road in scene.QueryPolylinesNear(end.X,end.Y,7f))
            {
                bool forward = Xz(road.pointsXZ[0]).DistanceSquaredTo(end)<9f;
                if (!forward && Xz(road.pointsXZ[^1]).DistanceSquaredTo(end)>=9f) continue;
                if (FloodedJunctionArm(road,forward,water,scene.Terrain)) queue.Enqueue(road);
            }
        }

        private bool FloodedJunctionArm(RoadPolyline road, bool forward, GodotInlandWater water, WorldTerrainSampler terrain)
        {
            var pts=road.pointsXZ;
            int i=forward ? 0 : pts.Count-1, step=forward ? 1 : -1;
            float distance=0;
            // A junction crown can stand dry on a narrow spit while a connected lane dips back into water.
            while ((uint)(i+step)<(uint)pts.Count && distance<65f)
            {
                var a=Xz(pts[i]); var b=Xz(pts[i+step]); float length=a.DistanceTo(b);
                int samples=Math.Max(1,Mathf.CeilToInt(length/4f));
                for (int k=0;k<=samples && distance+length*k/samples<=65f;k++)
                {
                    var p=a.Lerp(b,k/(float)samples);
                    if (CoastalWater(p,water,terrain)>=terrain.Sample(p.X,p.Y)-.15f) return true;
                }
                i+=step; distance+=length;
            }
            return false;
        }

        private float CoastalWater(Vector2 p, GodotInlandWater water, WorldTerrainSampler terrain)
        {
            float level = WaterLevel(p,water);
            if (float.IsFinite(level) || !HasWater || WaterSurface==null) return level;
            // Low raster water includes a single shore apron in the actual water mesh.
            var c = CoastalCell(p);
            float bed = WaterY(p.X,p.Y,float.NegativeInfinity);
            if (bed < -1000 || !float.IsFinite(bed))
            {
                var middle = CoastalPoint(c.X,c.Y);
                bed = terrain.Sample(middle.X,middle.Y)+.15f;
            }
            for (int z=Math.Max(0,c.Y-1);z<=Math.Min(GridH-1,c.Y+1);z++)
                for (int x=Math.Max(0,c.X-1);x<=Math.Min(GridW-1,c.X+1);x++)
                    if (WaterMask[z*GridW+x]>0) level=MathF.Max(level,WaterSurface[z*GridW+x]);
            return level<=2.5f && level>=-1000f && level<=bed+.6f ? level : float.NegativeInfinity;
        }

        private void SpreadGrade(Vector2I station, float level, Dictionary<int,float> design)
        {
            const float maximumReach = 480f;
            int reach = Mathf.CeilToInt(maximumReach/Cell);
            for (int z=Math.Max(0,station.Y-reach);z<=Math.Min(GridH-1,station.Y+reach);z++)
                for (int x=Math.Max(0,station.X-reach);x<=Math.Min(GridW-1,station.X+reach);x++)
                {
                    float distance = station.DistanceTo(new Vector2I(x,z))*Cell;
                    if (distance > maximumReach) continue;
                    float y = level - 0.075f*MathF.Max(0,distance-Cell*1.75f);
                    int index = z*GridW+x;
                    if (y>design.GetValueOrDefault(index,float.NegativeInfinity)) design[index]=y;
                }
        }

        private void FitRoadEarthwork(RoadPolyline road, WorldTerrainSampler terrain, Dictionary<int,float> design,
            Dictionary<int,float> floors)
        {
            for (int i=1;i<road.pointsXZ.Count;i++)
                FitEarthworkSegment(Xz(road.pointsXZ[i-1]),Xz(road.pointsXZ[i]),road.widthMeters*.5f,terrain,design,floors);
        }

        private void FitEarthworkSegment(Vector2 a, Vector2 b, float half, WorldTerrainSampler terrain,
            Dictionary<int,float> design, Dictionary<int,float> floors)
        {
            float platform = half + Cell*1.42f + 2f;
            float extent = platform+80f;
            var first = CoastalCell(a.Min(b)-Vector2.One*extent);
            var last = CoastalCell(a.Max(b)+Vector2.One*extent);
            var delta=b-a;
            float length2=MathF.Max(.001f,delta.LengthSquared());
            for (int z=Math.Max(0,first.Y);z<=Math.Min(GridH-1,last.Y);z++)
                for (int x=Math.Max(0,first.X);x<=Math.Min(GridW-1,last.X);x++)
                {
                    int index=z*GridW+x;
                    if (!design.TryGetValue(index,out var crest)) continue;
                    var p=CoastalPoint(x,z);
                    var nearest=a+delta*Mathf.Clamp((p-a).Dot(delta)/length2,0,1);
                    float y=crest-.55f*MathF.Max(0,p.DistanceTo(nearest)-platform);
                    if (y>terrain.Sample(p.X,p.Y) && y>floors.GetValueOrDefault(index,float.NegativeInfinity)) floors[index]=y;
                }
        }

        private static void RegradeTrafficProfile(RoadPolyline road, WorldTerrainSampler original, WorldTerrainSampler raised)
        {
            if (road.profileY?.Count != road.pointsXZ.Count) return;
            for (int i=0;i<road.pointsXZ.Count;i++)
            {
                var p=road.pointsXZ[i];
                float bed=raised.SampleSurfaceMax(p.x,p.y);
                if (bed>original.SampleSurfaceMax(p.x,p.y)+.01f)
                    road.profileY[i]=MathF.Max(road.profileY[i],bed+.18f);
            }
        }

        private void StampCoastalGrade(Dictionary<int,float> floors)
        {
            var keys=new List<int>(floors.Keys); keys.Sort();
            ulong hash=14695981039346656037UL;
            foreach (var i in keys)
            {
                hash=(hash^(uint)i)*1099511628211UL;
                hash=(hash^(uint)BitConverter.SingleToInt32Bits(floors[i]))*1099511628211UL;
            }
            _coastalGradeHash=hash;
        }
    }
}
