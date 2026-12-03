// Tests alternative kerb faces on corner parcels without crossing surrounding lots or another road.
using System;
using System.Collections.Generic;
using Godot;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike;

internal sealed partial class ResidentialStreetAccess
{
    private readonly List<(float Distance,RoadPolyline Road,Vector2 Closest)> _frontageOptions=new();

    private bool _blockedByCarriageway;

    private bool TrySecondaryFrontages(int id,WorldSimBuildingMeta b,float[] parcel,RoadPolyline primary,List<RoadPolyline> nearby)
    {
        var center=new Vector2(b.X,b.Z);
        var primaryPoint=Project(center,primary);
        _frontageOptions.Clear();
        foreach(var road in nearby)
        {
            if(road.id==primary.id||road.pointsXZ?.Count<2||road.isDirtTrack||road.roadClass==RoadClass.Highway)continue;
            var at=Project(center,road);
            float distance=center.DistanceSquaredTo(at);
            if(distance>38f*38f || at.DistanceSquaredTo(primaryPoint)<16f)continue;
            // A street beyond the primary road would require driving through another carriageway.
            var ray=at-center;
            float t=Math.Clamp((primaryPoint-center).Dot(ray)/MathF.Max(.01f,distance),0f,1f);
            if(t<.98f && (center+ray*t).DistanceTo(primaryPoint)<primary.widthMeters*.5f+1.5f)continue;
            _frontageOptions.Add((distance,road,at));
        }
        _frontageOptions.Sort((a,b)=>a.Distance!=b.Distance?a.Distance.CompareTo(b.Distance):a.Road.id.CompareTo(b.Road.id));
        foreach(var option in _frontageOptions)
            if(FitParkingAlongFacade(id,b,parcel,option.Road,option.Closest))return true;
        return false;
    }

    private void FitClearParcelParking(int id,Vector2 center,float[] lot,List<RoadPolyline> roads)
    {
        var candidates=new List<Vector2>();
        var min=new Vector2(float.PositiveInfinity,float.PositiveInfinity);var max=-min;
        for(int i=0;i<lot.Length;i+=2){var p=new Vector2(lot[i],lot[i+1]);min=min.Min(p);max=max.Max(p);}
        min=min.Max(center-Vector2.One*20f);max=max.Min(center+Vector2.One*20f);
        for(float x=min.X+.25f;x<max.X;x+=.5f)
        for(float z=min.Y+.25f;z<max.Y;z+=.5f)
        {
            var p=new Vector2(x,z);
            if(center.DistanceSquaredTo(p)<=400f&&Inside(lot,p)&&!Blocked(p))candidates.Add(p);
        }
        candidates.Sort((a,b)=>a.DistanceSquaredTo(center).CompareTo(b.DistanceSquaredTo(center)));
        _frontageOptions.Clear();
        foreach(var road in roads)
        {
            if(road.pointsXZ?.Count<2||road.isDirtTrack||road.roadClass==RoadClass.Highway)continue;
            var p=Project(center,road);
            if(center.DistanceSquaredTo(p)<=48f*48f)_frontageOptions.Add((center.DistanceSquaredTo(p),road,p));
        }
        _frontageOptions.Sort((a,b)=>a.Distance!=b.Distance?a.Distance.CompareTo(b.Distance):a.Road.id.CompareTo(b.Road.id));
        foreach(var option in _frontageOptions)
            if(candidates.Exists(p=>TryBay(id,lot,option.Road,p)))return;
    }

    private bool CrossesAnotherRoad(Run run,RoadPolyline owner)
    {
        var middle=run.Start.Lerp(run.Mouth,.5f);
        float length=run.Start.DistanceTo(run.Mouth);
        var roads=_scene.QueryPolylinesNear(middle.X,middle.Y,length*.5f+24f);
        foreach(var road in roads)
        {
            if(ReferenceEquals(road,owner)||road.pointsXZ?.Count<2)continue;
            float half= MathF.Max(road.isDirtTrack?1f:2.4f,road.widthMeters*.5f);
            if(IntersectsLane(run,road,half))return true;
        }
        return false;
    }

    // Project each source segment against the full parking rectangle and its four rounded clearance corners.
    private static bool IntersectsLane(Run run,RoadPolyline road,float half)
    {
        var along=run.Along;var across=run.Across;
        float length=run.Start.DistanceTo(run.Mouth);
        var corner=new Vector2(length*.5f,run.HalfWidth);
        var middle=run.Start.Lerp(run.Mouth,.5f);
        Vector2 ToLocal(UnityEngine.Vector2 v)
        {
            var pos=new Vector2(v.x,v.y)-middle;
            return new(pos.Dot(along),pos.Dot(across));
        }
        var a=ToLocal(road.pointsXZ[0]);
        for(int i=1;i<road.pointsXZ.Count;i++)
        {
            var b=ToLocal(road.pointsXZ[i]);
            if(SegmentHitsParking(a,b,corner,half))return true;
            a=b;
        }
        return false;
    }

    private static bool SegmentHitsParking(Vector2 a,Vector2 b,Vector2 halfSize,float radius)
    {
        var ab=b-a;
        bool HitsBox(float x,float y)
        {
            float begin=0f,end=1f;
            return Clip(a.X,ab.X,-x,x,ref begin,ref end) && Clip(a.Y,ab.Y,-y,y,ref begin,ref end);
        }
        if(HitsBox(halfSize.X+radius,halfSize.Y)||HitsBox(halfSize.X,halfSize.Y+radius))return true;
        float len=MathF.Max(.00001f,ab.LengthSquared());
        for(int x=-1;x<=1;x+=2)
        for(int y=-1;y<=1;y+=2)
        {
            var corner=new Vector2(x*halfSize.X,y*halfSize.Y);
            float t=Math.Clamp((corner-a).Dot(ab)/len,0f,1f);
            if(corner.DistanceSquaredTo(a+ab*t)<radius*radius)return true;
        }
        return false;
    }

    private bool InAnotherParcel(float[] own,Vector2 point)
    {
        if(Inside(own,point)||!_parcels.TryGetValue(Key(point),out var nearby))return false;
        foreach(var lot in nearby)
            if(!ReferenceEquals(lot,own)&&Inside(lot,point))return true;
        return false;
    }
}
