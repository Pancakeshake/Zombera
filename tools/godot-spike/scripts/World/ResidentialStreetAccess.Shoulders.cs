// Fits the gravel beside raised private driveways into the terrain or a neighboring concrete sidewalk.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike;

internal sealed partial class ResidentialStreetAccess
{
    private sealed class ShoulderProbe
    {
        internal Vector2 Origin,Out;
        internal float Gap=float.PositiveInfinity,Y;
    }

    private readonly Dictionary<Vector2I,List<ShoulderProbe>> _shoulderGrid=new();
    private readonly Dictionary<(int,int),ShoulderProbe[]> _shoulderRuns=new();
    private int _shoulderCount;
    private const float ShoulderReach=1.45f;

    private void BeginShoulders(Vector2 focus,float radius)
    {
        _shoulderGrid.Clear();_shoulderRuns.Clear();
        foreach(var run in Runs)
        {
            if(!run.Vehicle||run.Mouth.DistanceSquaredTo(focus)>radius*radius)continue;
            IndexShoulder(run,-1);IndexShoulder(run,1);
        }
    }

    private void IndexShoulder(Run run,int side)
    {
        int steps=(int)MathF.Ceiling(run.Start.DistanceTo(run.Mouth));
        var samples=new ShoulderProbe[steps+1];
        _shoulderRuns[(run.Building,side)]=samples;
        var outward=run.Across*side;
        for(int i=0;i<=steps;i++)
        {
            var start=run.Start.Lerp(run.Mouth,(float)i/steps)+outward*run.HalfWidth;
            var end=start+outward*ShoulderReach;
            var probe=new ShoulderProbe{Origin=start,Out=outward};
            samples[i]=probe;
            Index(_shoulderGrid,start.Min(end),start.Max(end),probe);
        }
    }

    private void SampleShoulders(Vector3 a,Vector3 b,Vector3 c,Color color,Vector2I lo,Vector2I hi)
    {
        if(color.R<.41f||color.R>.56f||MathF.Abs(color.R-color.G)>.035f)return;
        for(int z=lo.Y;z<=hi.Y;z++)
        for(int x=lo.X;x<=hi.X;x++)
        {
            if(!_shoulderGrid.TryGetValue(new(x,z),out var probes))continue;
            foreach(var probe in probes)
            {
                HitShoulderEdge(probe,a,b);HitShoulderEdge(probe,b,c);HitShoulderEdge(probe,c,a);
            }
        }
    }

    private static void HitShoulderEdge(ShoulderProbe probe,Vector3 a,Vector3 b)
    {
        var start=new Vector2(a.X,a.Z)-probe.Origin;
        var edge=new Vector2(b.X-a.X,b.Z-a.Z);
        float det=probe.Out.Cross(edge);
        if(MathF.Abs(det)<.00001f)return;
        float distance=start.Cross(edge)/det, t=start.Cross(probe.Out)/det;
        if(t<0f||t>1f||distance<0f||distance>ShoulderReach||distance>=probe.Gap)return;
        probe.Gap=distance;probe.Y=Mathf.Lerp(a.Y,b.Y,t);
    }

    private void AddShoulder(SurfaceTool st,Vector2 a,Vector2 b,float ay,float by,Run run,int side)
    {
        var left=new Vector3(a.X,ay-.008f,a.Y);var right=new Vector3(b.X,by-.008f,b.Y);
        var leftToe=ShoulderToe(a,ay,run,side);var rightToe=ShoulderToe(b,by,run,side);
        if(left.DistanceSquaredTo(leftToe)<.0001f && right.DistanceSquaredTo(rightToe)<.0001f)return;
        // Godot fronts use clockwise winding. The outer verge has the same top orientation as the paving.
        ShoulderVertex(st,left);ShoulderVertex(st,right);ShoulderVertex(st,leftToe);
        ShoulderVertex(st,leftToe);ShoulderVertex(st,right);ShoulderVertex(st,rightToe);
        _shoulderCount++;
    }

    private Vector3 ShoulderToe(Vector2 point,float y,Run run,int side)
    {
        float length=run.Start.DistanceTo(run.Mouth);
        var outward=run.Across*side;
        float grade=Ground(point), height=y-grade;
        float width=height>.07f?Math.Clamp(height*2.25f,.22f,ShoulderReach):0f;
        var toe=point+outward*width;
        float elevation=width>0f?Ground(toe)+.012f:y-.008f;
        if(!_shoulderRuns.TryGetValue((run.Building,side),out var probes))return new(toe.X,elevation,toe.Y);
        float position=Math.Clamp((point-run.Start).Dot(run.Along)/length,0f,1f)*(probes.Length-1);
        int i=(int)position;
        var a=probes[i];var b=probes[Math.Min(i+1,probes.Length-1)];
        if(!float.IsFinite(a.Gap)||!float.IsFinite(b.Gap))return new(toe.X,elevation,toe.Y);
        float gap=Mathf.Lerp(a.Gap,b.Gap,position-i),walk=Mathf.Lerp(a.Y,b.Y,position-i);
        if(MathF.Abs(walk-y)>.40f)return new(toe.X,elevation,toe.Y);
        toe=point+outward*MathF.Max(0f,gap+.015f);
        return new(toe.X,walk+.002f,toe.Y);
    }

    private static void ShoulderVertex(SurfaceTool st,Vector3 p){st.SetUV(new(p.X,p.Z));st.AddVertex(p);}
}
