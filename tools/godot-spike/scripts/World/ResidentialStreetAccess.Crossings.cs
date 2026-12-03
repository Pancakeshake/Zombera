// Measures the rendered carriageway and sidewalk where each driveway leaves the street.
using System;
using System.Collections.Generic;
using Godot;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike;

internal sealed partial class ResidentialStreetAccess
{
    internal readonly record struct SurfaceFit(float RoadY,float LipY,float WalkY,float BackY,float BackDepth=1.48f,
        float LeftDepth=float.NaN,float LeftY=float.NaN,float RightDepth=float.NaN,float RightY=float.NaN)
    {
        internal Vector2 At(float lateral)
        {
            var center=new Vector2(BackDepth,BackY);
            var edge=lateral<0f?new Vector2(LeftDepth,LeftY):new Vector2(RightDepth,RightY);
            return edge.IsFinite()?center.Lerp(edge,MathF.Min(1f,MathF.Abs(lateral))):center;
        }
    }
    internal readonly Dictionary<int,SurfaceFit> FitsByBuilding=new();
    private static int FitKey(Run run)=>run.Vehicle?run.Building:~run.Building;

    internal void FitCrossings(Vector3[] vertices,Vector3[] normals,Color[] colors,Vector2 focus,float radius)
    {
        FitsByBuilding.Clear();
        _parkingGrades.Clear();
        BeginShoulders(focus,radius);
        var sites=new Dictionary<Vector2I,List<(Run run,int kind,Vector2 at)>>();
        var readings=new Dictionary<int,float[]>();
        foreach(var run in Runs)
        {
            if(run.Mouth.DistanceSquaredTo(focus)>radius*radius)continue;
            var heights=new float[10]; Array.Fill(heights,float.NegativeInfinity);
            readings[FitKey(run)]=heights;
            IndexReading(sites,run,0,-.48f);IndexReading(sites,run,1,.14f);
            IndexReading(sites,run,2,1.22f);IndexReading(sites,run,3,1.48f);
            if(run.Vehicle)Index(sites,run.Mouth-Vector2.One*6f,run.Mouth+Vector2.One*6f,(run,4,run.Mouth));
        }
        if(readings.Count==0)return;
        for(int i=0;i+2<vertices.Length;i+=3)
        {
            var a=vertices[i];var b=vertices[i+1];var c=vertices[i+2];
            if(normals[i].Y<.68f || MathF.Abs((b.X-a.X)*(c.Z-a.Z)-(c.X-a.X)*(b.Z-a.Z))<.0001f)continue;
            var lo=Key(new(MathF.Min(a.X,MathF.Min(b.X,c.X)),MathF.Min(a.Z,MathF.Min(b.Z,c.Z))));
            var hi=Key(new(MathF.Max(a.X,MathF.Max(b.X,c.X)),MathF.Max(a.Z,MathF.Max(b.Z,c.Z))));
            SampleShoulders(a,b,c,colors[i],lo,hi);
            for(int z=lo.Y;z<=hi.Y;z++)
            for(int x=lo.X;x<=hi.X;x++)
                if(sites.TryGetValue(new(x,z),out var samples)) SampleTriangle(samples,readings,a,b,c,colors[i]);
        }
        foreach(var item in readings)
        {
            var h=item.Value;
            // At a kerb return the back edge may intersect one corner of the driveway before its center.
            if(!float.IsFinite(h[4]))InferCenterFromEdges(h);
            if(h[4]>.45f)
            {
                float y=h[5];
                FitsByBuilding[item.Key]=new(float.IsFinite(h[0])?h[0]:y,float.IsFinite(h[1])?h[1]:y,
                    float.IsFinite(h[2])?h[2]:y,y,h[4],h[6],h[7],h[8],h[9]);
            }
            else if(float.IsFinite(h[3]) && (item.Key<0 || float.IsFinite(h[0])&&float.IsFinite(h[1])&&float.IsFinite(h[2])))
                FitsByBuilding[item.Key]=new(h[0],h[1],h[2],h[3]);
        }
        foreach(var run in Runs)
            if(run.Vehicle&&FitsByBuilding.TryGetValue(run.Building,out var fitted))_parkingGrades[run.Building]=ParkingGradeFor(run,fitted);
    }

    private static void InferCenterFromEdges(float[] h)
    {
        if(!float.IsFinite(h[6])&&!float.IsFinite(h[8]))return;
        int first=float.IsFinite(h[6])?6:8;
        int second=float.IsFinite(h[8])?8:6;
        h[4]=(h[first]+h[second])*.5f;
        h[5]=(h[first+1]+h[second+1])*.5f;
    }

    private static void IndexReading(Dictionary<Vector2I,List<(Run,int,Vector2)>> sites,Run r,int kind,float depth)
    {
        var p=r.Mouth+r.Out*depth;
        var key=Key(p);
        if(!sites.TryGetValue(key,out var list))sites[key]=list=new();
        list.Add((r,kind,p));
    }

    private static void SampleTriangle(List<(Run run,int kind,Vector2 at)> samples,Dictionary<int,float[]> readings,
        Vector3 a,Vector3 b,Vector3 c,Color color)
    {
        bool road=color.R<.31f && MathF.Abs(color.R-color.G)<.012f;
        bool concrete=color.R>=.41f && color.R<=.56f && MathF.Abs(color.R-color.G-.01f)<.018f;
        if(!road&&!concrete)return;
        var ab=new Vector2(b.X-a.X,b.Z-a.Z);var ac=new Vector2(c.X-a.X,c.Z-a.Z);
        float det=ab.Cross(ac);
        foreach(var sample in samples)
        {
            if(sample.kind==4)
            {
                if(MathF.Abs(color.R-RoadMeshStreamBuilder.DrivewaySlabRed)<.0001f)
                {
                    var measurements=readings[FitKey(sample.run)];
                    ReadApronBack(sample.run,a,b,c,measurements,4,0f);
                    ReadApronBack(sample.run,a,b,c,measurements,6,-sample.run.HalfWidth);
                    ReadApronBack(sample.run,a,b,c,measurements,8,sample.run.HalfWidth);
                }
                continue;
            }
            if((sample.kind==0)!=road)continue;
            var ap=sample.at-new Vector2(a.X,a.Z);
            float u=ap.Cross(ac)/det,v=ab.Cross(ap)/det;
            if(u<-.001f||v<-.001f||u+v>1.001f)continue;
            var h=readings[FitKey(sample.run)];
            h[sample.kind]=MathF.Max(h[sample.kind],a.Y+(b.Y-a.Y)*u+(c.Y-a.Y)*v);
        }
    }
    private static void ReadApronBack(Run run,Vector3 a,Vector3 b,Vector3 c,float[] readings,int offset,float lateral)
    {
        void Intersect(Vector3 p,Vector3 q)
        {
            float pa=(new Vector2(p.X,p.Z)-run.Mouth).Dot(run.Across)-lateral;
            float qa=(new Vector2(q.X,q.Z)-run.Mouth).Dot(run.Across)-lateral;
            if(pa*qa>0f||MathF.Abs(pa-qa)<.00001f)return;
            var at=p.Lerp(q,pa/(pa-qa));
            float depth=(new Vector2(at.X,at.Z)-run.Mouth).Dot(run.Out);
            if(depth<=readings[offset]||depth<.45f||depth>4f)return;
            readings[offset]=depth;
            readings[offset+1]=at.Y;
        }
        Intersect(a,b);Intersect(b,c);Intersect(c,a);
    }
}
