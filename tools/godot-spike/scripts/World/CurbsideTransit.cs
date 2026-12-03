// Snap exported stop destinations to usable sidewalk frontage on the conditioned, two-way street network.
using System;
using System.Collections.Generic;
using Godot;
using Zombera.World.Roads;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike;

internal sealed class CurbsideTransit
{
    internal const float HalfLength = 6f, Depth = 4.6f;
    internal const float AlternateReach = 72f;
    internal sealed record Stop(string Name, Vector2 Curb, Vector2 Forward, Vector2 Outward, float Y,
        float Grade, float Crossfall, int RoadId, bool Urban, int SiteIndex)
    {
        internal Vector2 Point(float along,float back) => Curb + Forward*along + Outward*back;
        internal Vector3? FittedDeck { get; set; }
        internal List<Stop> Alternatives { get; } = new();
        internal bool Surveyed { get; set; }
        internal Vector4 EarthCorners { get; set; }
        internal Vector3 Deck => FittedDeck ?? new Vector3(Y,Grade,Crossfall);
        internal float Height(float along,float back) => Deck.X + Deck.Y*along + Deck.Z*back;
        internal float FoundationDepth()
        {
            float front=Math.Max(Height(-HalfLength,0)-EarthCorners.X,Height(HalfLength,0)-EarthCorners.Y);
            float back=Math.Max(Height(-HalfLength,Depth)-EarthCorners.Z,Height(HalfLength,Depth)-EarthCorners.W);
            return Math.Max(0.25f,Math.Max(front,back)+0.12f);
        }
        internal bool Contains(Vector2 p,float radius)
        {
            var d=p-Curb;
            float depth=d.Dot(Outward);
            return Math.Abs(d.Dot(Forward))<=HalfLength+radius && depth>=-1f-radius && depth<=Depth+radius;
        }
    }

    private readonly record struct Candidate(Vector2 Center,Vector2 Tangent,float HalfWidth,int RoadId,float Score);
    private readonly GodotWorldSceneData _data;
    private readonly LoadedWorldSimScene _scene;
    private readonly Func<float,float,float> _height;
    private readonly Func<Vector2,float,bool> _blocked;
    private readonly List<Stop> _stops = new();

    internal CurbsideTransit(GodotWorldSceneData data,LoadedWorldSimScene scene,Func<float,float,float> height,
        Func<Vector2,float,bool> blocked)
    {
        _data=data; _scene=scene; _height=height; _blocked=blocked;
    }

    internal List<Stop> Plan()
    {
        var sites=_data.TransitSites;
        if (sites.Count==0 && _scene.Cities!=null)
        {
            sites = new();
            foreach (var city in _scene.Cities)
                if (city?.Settlement is { } s) sites.Add(new(s.Name,new Vector2(s.CenterX,s.CenterZ),true));
        }
        for (int i=0;i<sites.Count;i++) Place(sites[i],i);
        return _stops;
    }

    private void Place(GodotWorldSceneData.TransitSite site,int index)
    {
        var candidates = new List<Candidate>();
        float radius=site.Urban ? 145f : 210f;
        foreach (var road in _scene.QueryPolylinesNear(site.Point.X,site.Point.Y,radius))
            Collect(road,site.Point,radius,candidates);
        candidates.Sort((a,b)=>a.Score!=b.Score ? a.Score.CompareTo(b.Score) : a.RoadId.CompareTo(b.RoadId));
        foreach (var candidate in candidates)
        {
            float side=(site.Point-candidate.Center).Dot(Right(candidate.Tangent))>=0f ? 1f : -1f;
            if (!TrySide(candidate,side,site,index,out var stop) && !TrySide(candidate,-side,site,index,out stop)) continue;
            _stops.Add(stop);
            PlaceReturn(candidates,stop,site,index);
            foreach(var primary in _stops)
                if(primary.SiteIndex==index)FindAlternatives(primary,candidates,site,index);
            return;
        }
    }

    private void FindAlternatives(Stop primary,List<Candidate> choices,GodotWorldSceneData.TransitSite site,int index)
    {
        foreach(var c in choices)
        {
            if(!SameStreetFrontage(c,primary))continue;
            float sign=Right(c.Tangent).Dot(primary.Outward)>0 ? 1f : -1f;
            var curb=c.Center+Right(c.Tangent)*sign*c.HalfWidth;
            float d=curb.DistanceSquaredTo(primary.Curb);
            if(d<4.5f*4.5f || d>AlternateReach*AlternateReach || NearAlternative(primary.Alternatives,curb))continue;
            if(TrySide(c,sign,site,index,out var stop))primary.Alternatives.Add(stop);
            if(primary.Alternatives.Count>=16)break;
        }
        primary.Alternatives.Sort((a,b)=>a.Curb.DistanceSquaredTo(primary.Curb).CompareTo(b.Curb.DistanceSquaredTo(primary.Curb)));
    }

    private static bool SameStreetFrontage(Candidate candidate,Stop first)
    {
        if(Math.Abs(candidate.Tangent.Dot(first.Forward))<.90f)return false;
        if(candidate.RoadId==first.RoadId)return true;
        // Junctions split a single street into exported road IDs. Accept the continuation of its
        // centerline, while ruling out displaced parallel streets and transverse junction arms.
        var center=first.Curb-first.Outward*candidate.HalfWidth;
        var displacement=candidate.Center-center;
        return Math.Abs(displacement.Dot(first.Outward))<=3.5f &&
            Math.Abs(displacement.Dot(Right(candidate.Tangent)))<=3.5f;
    }

    private static bool NearAlternative(List<Stop> options,Vector2 point)
    {
        foreach(var option in options)if(option.Curb.DistanceSquaredTo(point)<4.5f*4.5f)return true;
        return false;
    }

    private void PlaceReturn(List<Candidate> choices,Stop first,GodotWorldSceneData.TransitSite site,int index)
    {
        foreach (var c in choices)
        {
            if (!SameStreetFrontage(c,first) || Math.Abs(c.Tangent.Dot(first.Forward))<0.94f) continue;
            float run=Math.Abs((c.Center-first.Curb).Dot(first.Forward));
            if (run is < 8f or > 40f) continue;
            float side=Right(c.Tangent).Dot(first.Outward)>0f ? -1f : 1f;
            if (!TrySide(c,side,site,index,out var stop)) continue;
            _stops.Add(stop);
            return;
        }
    }

    private static void Collect(RoadPolyline road,Vector2 target,float radius,List<Candidate> result)
    {
        if (road.isDirtTrack || road.isServiceLane || road.isStreetGradeLane || road.roadClass==RoadClass.Highway ||
            road.widthMeters<5.6f || road.pointsXZ.Count<2) return;
        var pts=road.pointsXZ;
        float total=0;
        for (int i=1;i<pts.Count;i++) total+=(pts[i]-pts[i-1]).magnitude;
        float next=12f,start=0f;
        for (int i=1;i<pts.Count && next<=total-12f;i++)
        {
            var a=new Vector2(pts[i-1].x,pts[i-1].y);
            var delta=new Vector2(pts[i].x-a.X,pts[i].y-a.Y);
            float length=delta.Length();
            if(length<0.001f) continue;
            var tangent=delta/length;
            while(next<=start+length && next<=total-12f)
            {
                var p=a+tangent*(next-start);
                float distance=target.DistanceTo(p);
                if(distance<=radius)
                {
                    float penalty=road.roadClass==RoadClass.Arterial ? 0f : Math.Max(2f,15f-road.widthMeters);
                    result.Add(new(p,tangent,road.widthMeters*0.5f,road.id,distance+penalty));
                }
                next+=4f;
            }
            start+=length;
        }
    }

    private bool TrySide(Candidate c,float sign,GodotWorldSceneData.TransitSite site,int index,out Stop stop)
    {
        stop=default;
        var forward=c.Tangent*sign; var side=Right(forward); var curb=c.Center+side*c.HalfWidth;
        if(ConflictsWithDestination(curb,index))return false;
        foreach(var span in _data.RoadBridges)
            if(span.TryFloor(c.Center,out _, -3f))return false;
        foreach(var span in _data.RoadTunnels)
            if(span.TryFloor(c.Center,out _, -3f))return false;
        if (!Clear(curb,forward,side)) return false;
        float y=Ground(curb), grade=(Ground(curb+forward*HalfLength)-Ground(curb-forward*HalfLength))/(2f*HalfLength);
        float cross=(Ground(curb+side*Depth)-y)/Depth;
        if(Math.Abs(grade)>0.085f || Math.Abs(cross)>0.085f) return false;
        stop=new(site.Name,curb,forward,side,y+0.17f,grade,Math.Clamp(cross,-0.02f,0.02f),c.RoadId,site.Urban,index);
        stop.EarthCorners=new Vector4(Ground(stop.Point(-HalfLength,0)),Ground(stop.Point(HalfLength,0)),
            Ground(stop.Point(-HalfLength,Depth)),Ground(stop.Point(HalfLength,Depth)));
        return true;
    }

    private bool ConflictsWithDestination(Vector2 point,int siteIndex)
    {
        foreach(var occupied in _stops)
        {
            if(occupied.SiteIndex==siteIndex)continue;
            if(occupied.Curb.DistanceSquaredTo(point)<110f*110f)return true;
            foreach(var alt in occupied.Alternatives)
                if(alt.Curb.DistanceSquaredTo(point)<110f*110f)return true;
        }
        return false;
    }

    private bool Clear(Vector2 curb,Vector2 forward,Vector2 side)
    {
        for(int along=-6;along<=6;along+=2)
        for(int row=0;row<=2;row++)
        {
            float depth=0.42f+row*2f;
            var p=curb+forward*along+side*depth;
            if(_data.IsWater(p.X,p.Y) || _blocked(p,depth)) return false;
        }
        return true;
    }

    private float Ground(Vector2 p)=>_height(p.X,p.Y);
    private static Vector2 Right(Vector2 f)=>new(-f.Y,f.X);
}
