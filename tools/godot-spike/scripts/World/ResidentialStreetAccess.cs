// Fits residential vehicle bays and approach corridors to exported parcels, buildings and road frontages.
using System;
using System.Collections.Generic;
using Godot;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike;

internal sealed partial class ResidentialStreetAccess
{
    internal readonly record struct Run(int Building, int Road, Vector2 Start, Vector2 Mouth, Vector2 Out, float HalfWidth, bool Vehicle)
    {
        internal Vector2 Along => (Mouth - Start).Normalized();
        internal Vector2 Across => Along.Orthogonal();
    }

    private const float BayLength = 5.5f;
    private const float DriveHalf = 1.55f;
    private const int Cell = 32;
    private readonly Dictionary<Vector2I, List<Run>> _grid = new();
    internal readonly List<Run> Runs = new();
    internal readonly RoadMeshStreamBuilder.DrivewayFrontages Frontages = new();
    internal string Fingerprint { get; private set; } = "empty";
    private readonly Dictionary<Vector2I, List<float[]>> _parcels = new();
    private readonly Dictionary<Vector2I, List<WorldSimBuildingMeta>> _buildings = new();
    private readonly LoadedWorldSimScene _scene;
    private readonly GodotWorldSceneData _data;
    private readonly GodotRoadShoulderGround _ground;
    private readonly Func<int,Vector2,BuildingEntryAccess> _entryAt;
    internal readonly Dictionary<int,float> DoorHeights=new();

    internal ResidentialStreetAccess(LoadedWorldSimScene scene, GodotWorldSceneData data, GodotLotGrader grader,Func<int,Vector2,BuildingEntryAccess> entryAt=null,Action<ResidentialStreetAccess> prepareEntrances=null,Action<int,Vector2,List<BuildingEntryAccess>> alternateEntries=null)
    {
        _scene = scene;
        _data = data;
        _entryAt=entryAt;
        _alternateEntries=alternateEntries;
        if (scene?.Terrain == null || scene.Buildings == null || data == null) return;
        _ground = new GodotRoadShoulderGround(scene.Terrain,grader,96);
        foreach (var lot in data.LotOutlines) IndexParcel(lot);
        foreach (var b in scene.Buildings)
        {
            var c = new Vector2(b.X,b.Z);
            var extent = new Vector2(b.Width,b.Depth).Length() * 0.5f + 0.4f;
            Index(_buildings, c - Vector2.One * extent, c + Vector2.One * extent, b);
        }
        prepareEntrances?.Invoke(this);
        for (var i = 0; i < scene.Buildings.Count; i++) PlanHouse(i, scene.Buildings[i]);
        using var buffer=new System.IO.MemoryStream();
        using var writer=new System.IO.BinaryWriter(buffer);
        foreach (var run in Runs) WriteFootprint(writer,run);
        foreach (var entry in _entryFootprints) WriteFootprint(writer,entry.Span);
        Fingerprint=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(buffer.ToArray())).ToLowerInvariant();
    }

    private static Vector2I Key(Vector2 p) => new(Mathf.FloorToInt(p.X/Cell), Mathf.FloorToInt(p.Y/Cell));

    private static void Index<T>(Dictionary<Vector2I,List<T>> grid, Vector2 min, Vector2 max, T item)
    {
        var lo = Key(min); var hi = Key(max);
        for (int z=lo.Y; z<=hi.Y; z++)
        for (int x=lo.X; x<=hi.X; x++)
        {
            var k = new Vector2I(x,z);
            if (!grid.TryGetValue(k, out var list)) grid[k] = list = new();
            list.Add(item);
        }
    }

    private void IndexParcel(float[] outline)
    {
        if (outline.Length < 6) return;
        var min = new Vector2(float.PositiveInfinity,float.PositiveInfinity); var max = -min;
        for (int i=0;i<outline.Length;i+=2)
        {
            var p = new Vector2(outline[i],outline[i+1]);
            min=min.Min(p); max=max.Max(p);
        }
        Index(_parcels,min,max,outline);
    }

    private static bool Inside(float[] ring, Vector2 p)
    {
        bool inside = false;
        for(int i=0,j=ring.Length-2;i<ring.Length;j=i,i+=2)
        {
            float za=ring[i+1], zb=ring[j+1];
            if ((za>p.Y)!=(zb>p.Y) && p.X < (ring[j]-ring[i])*(p.Y-za)/(zb-za)+ring[i]) inside=!inside;
        }
        return inside;
    }

        internal static bool IsDetachedResidentialHouse(WorldSimBuildingMeta b, Vector2 townAnchor, float maxDist2)
        {
            if (b == null || b.Width < 4.2f || b.Depth < 4.0f || b.Height >= BuildingKitMatcher.TowerMinH || b.Width * b.Depth > 420f) return false;
            if ((b.X - townAnchor.X) * (b.X - townAnchor.X) + (b.Z - townAnchor.Y) * (b.Z - townAnchor.Y) > maxDist2 || string.IsNullOrEmpty(b.Use)) return false;
            return b.Use.Contains("house", StringComparison.OrdinalIgnoreCase) || b.Use.Contains("res", StringComparison.OrdinalIgnoreCase) || b.Use.Contains("home", StringComparison.OrdinalIgnoreCase) || b.Use.Contains("dwelling", StringComparison.OrdinalIgnoreCase) || (b.Use.Equals("other", StringComparison.OrdinalIgnoreCase) && b.Height < 10.5f);
        }

    private void PlanHouse(int id, WorldSimBuildingMeta b)
    {
        if (!IsDetachedResidentialHouse(b,new(b.X,b.Z),0f)) return;
        var center = new Vector2(b.X,b.Z);
        if (!_parcels.TryGetValue(Key(center),out var lots)) return;
        var parcel = lots.Find(p=>Inside(p,center));
        if(parcel==null) return;
        var roads = _scene.QueryPolylinesNear(b.X,b.Z,48f);
        if (!Frontage(center,roads,out var road,out var nearest)) return;
        PlanPedestrian(id,parcel,road,nearest);
        _blockedByCarriageway=false;
        if(FitParkingAlongFacade(id,b,parcel,road,nearest)||TrySecondaryFrontages(id,b,parcel,road,roads))return;
        if(_blockedByCarriageway)FitClearParcelParking(id,center,parcel,roads);
    }

    private bool FitParkingAlongFacade(int id,WorldSimBuildingMeta b,float[] parcel,RoadPolyline road,Vector2 nearest)
    {
        var center=new Vector2(b.X,b.Z);
        var towards=(nearest-center).Normalized();
        var right=new Vector2(MathF.Cos(b.YawRad),-MathF.Sin(b.YawRad));
        var outDir=new Vector2(-right.Y,right.X);
        float halfWidth=b.Width*.5f, halfDepth=b.Depth*.5f;
        if(MathF.Abs(right.Dot(towards))>MathF.Abs(outDir.Dot(towards)))
        {
            (right,outDir)=(outDir,right);
            (halfWidth,halfDepth)=(halfDepth,halfWidth);
        }
        if(outDir.Dot(towards)<0)outDir=-outDir;
        var face=center+outDir*halfDepth;
        float first=(BuildingKitMatcher.SpatialHash(b.X,b.Z)&1)==0?1f:-1f;
        foreach(float sign in new[]{first,-first})
        {
            var side=face+right*(sign*(halfWidth+DriveHalf+.40f))-outDir*3.4f;
            if(TryBay(id,parcel,road,side)) return true;
            var front=face+outDir*.75f+right*(sign*MathF.Max(0f,halfWidth-DriveHalf-.4f));
            if(TryBay(id,parcel,road,front)) return true;
        }
        // A narrow front yard may still fit a full-length parking strip down the side of the house.
        for(float setback=5.5f;setback<=halfDepth*2f+1f;setback+=2f)
        {
            foreach(float sign in new[]{first,-first})
            {
                var side=face+right*(sign*(halfWidth+DriveHalf+.40f))-outDir*setback;
                if(TryBay(id,parcel,road,side))return true;
            }
        }
        return false;
    }

    private static bool Frontage(Vector2 p, List<RoadPolyline> roads, out RoadPolyline best, out Vector2 closest)
    {
        best=null; closest=default; float distance=48f*48f;
        foreach(var road in roads)
        {
            if (road.pointsXZ?.Count<2 || road.isDirtTrack) continue;
            var hit=Project(p,road);
            float d=p.DistanceSquaredTo(hit);
            if(d>=distance)continue;
            best=road;closest=hit;distance=d;
        }
        return best!=null && best.roadClass!=RoadClass.Highway;
    }

    private static Vector2 Project(Vector2 p,RoadPolyline road)
    {
        var best=Vector2.Zero; float near=float.PositiveInfinity;
        for(int i=1;i<road.pointsXZ.Count;i++)
        {
            var a=road.pointsXZ[i-1];var b=road.pointsXZ[i];
            var start=new Vector2(a.x,a.y);var d=new Vector2(b.x-a.x,b.y-a.y);
            var at=start+d*Math.Clamp((p-start).Dot(d)/MathF.Max(.00001f,d.LengthSquared()),0f,1f);
            float dist=p.DistanceSquaredTo(at);
            if(dist<near){best=at;near=dist;}
        }
        return best;
    }

    private bool TryBay(int id,float[] parcel,RoadPolyline road,Vector2 start)
    {
        var axis=Project(start,road);
        var outward=(start-axis).Normalized();
        var mouth=axis+outward*MathF.Max(2.4f,road.widthMeters*.5f);
        float length=start.DistanceTo(mouth);
        if(length<BayLength+2.5f || length>32f || start.DistanceTo(axis)<length) return false;
        var endA=road.pointsXZ[0]; var endB=road.pointsXZ[^1];
        if(axis.DistanceSquaredTo(new(endA.x,endA.y))<36f || axis.DistanceSquaredTo(new(endB.x,endB.y))<36f) return false;
        var run=new Run(id,road.id,start,mouth,outward,DriveHalf,true);
        if(!Fits(run,parcel) || !DrivableGrade(run))return false;
        if(CrossesAnotherRoad(run,road)){_blockedByCarriageway=true;return false;}
        Add(run);
        return true;
    }

    private bool Fits(Run run,float[] parcel)
    {
        int steps=(int)MathF.Ceiling(run.Start.DistanceTo(run.Mouth));
        var step=(run.Mouth-run.Start)/steps;
        for(int i=0;i<=steps;i++)
        {
            var p=run.Start+step*i;bool bay=step.Length()*i<=BayLength+.5f;
            var offset=run.Across*(run.HalfWidth+.12f);
            var left=p-offset;var right=p+offset;
            if(bay && (!Inside(parcel,left)||!Inside(parcel,right)))return false;
            if(Blocked(p)||Blocked(left)||Blocked(right))return false;
            if(!bay && (InAnotherParcel(parcel,left)||InAnotherParcel(parcel,right)))return false;
            float y=Height(p);
            if(MathF.Abs(Height(left)-Height(right))>offset.Length()*2f*.08f)return false;
            if(i>0 && MathF.Abs(y-Height(p-step))>step.Length()*(bay?.085f:.16f))return false;
        }
        return true;
    }

    private bool DrivableGrade(Run run)
    {
        var length=run.Start.DistanceTo(run.Mouth);
        int n=(int)MathF.Ceiling(length);
        var offset=run.Across*run.HalfWidth;
        float previous=Ground(run.Start),step=length/n;
        for(int i=0;i<=n;i++)
        {
            var p=run.Start.Lerp(run.Mouth,(float)i/n);
            float height=Ground(p);
            if(MathF.Abs(height-previous)>step*(step*i<=BayLength?.085f:.16f))return false;
            if(MathF.Abs(Ground(p-offset)-Ground(p+offset))>run.HalfWidth*2f*.08f)return false;
            previous=height;
        }
        return true;
    }

    private float Ground(Vector2 p)=>_ground.HeightAt(p.X,p.Y);
    private float Height(Vector2 p)=>_scene.Terrain.Sample(p.X,p.Y);

    private bool Blocked(Vector2 p,WorldSimBuildingMeta ignore=null)
    {
        if(_data.IsWater(p.X,p.Y))return true;
        if(!_buildings.TryGetValue(Key(p),out var list))return false;
        foreach(var b in list)
        {
            if(ReferenceEquals(b,ignore))continue;
            float dx=p.X-b.X,dz=p.Y-b.Z, c=MathF.Cos(b.YawRad),s=MathF.Sin(b.YawRad);
            if(MathF.Abs(dx*c-dz*s)<b.Width*.5f+.12f && MathF.Abs(dx*s+dz*c)<b.Depth*.5f+.12f)return true;
        }
        return false;
    }

    private void Add(Run run)
    {
        Runs.Add(run);
        if(run.Vehicle)Frontages.Add(run.Road,run.Mouth.X,run.Mouth.Y,run.Out.X,run.Out.Y,run.HalfWidth);
        IndexSpan(run);
    }

    private void IndexSpan(Run run)
    {
        var pad=Vector2.One*(run.HalfWidth+3f);
        Index(_grid,run.Start.Min(run.Mouth)-pad,run.Start.Max(run.Mouth)+pad,run);
    }

    internal bool Contains(Vector2 p,float clearanceMeters=0f)
    {
        if(!_grid.TryGetValue(Key(p),out var list))return false;
        foreach(var r in list)
        {
            var delta=p-r.Start;float along=delta.Dot(r.Along);
            if(along>=-clearanceMeters && along<=r.Start.DistanceTo(r.Mouth)+clearanceMeters &&
                MathF.Abs(delta.Dot(r.Across))<=r.HalfWidth+clearanceMeters)return true;
        }
        return false;
    }
}
