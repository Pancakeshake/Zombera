// Seat a boarding slab above the exact pavement and shoulder triangles uploaded by road streaming.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike;

internal static class TransitPadFitter
{
    private const float Half = CurbsideTransit.HalfLength, Depth = CurbsideTransit.Depth;
    private const float FinishLift = 0.025f;

    internal static List<CurbsideTransit.Stop> Fit(List<CurbsideTransit.Stop> stops,Vector2 focus,float radius,
        Vector3[] vertices,Vector3[] normals)
    {
        var groups=new List<List<Patch>>();
        var cells=new Dictionary<Vector2I,List<Patch>>();
        var changed=new List<CurbsideTransit.Stop>();
        foreach(var stop in stops)
        {
            if(stop.Curb.DistanceSquaredTo(focus)>Mathf.Pow(radius-CurbsideTransit.AlternateReach-14f,2))continue;
            var group=new List<Patch> { new(stop) };
            foreach(var alternative in stop.Alternatives)group.Add(new(alternative));
            foreach(var patch in group)Register(cells,patch);
            groups.Add(group);
        }
        if(groups.Count==0)return changed;
        for(int i=0;i<vertices.Length;i+=3)
        {
            if(normals[i].Y<0.65f)continue;
            var a=vertices[i]; var b=vertices[i+1]; var c=vertices[i+2];
            var lo=Cell(Math.Min(a.X,Math.Min(b.X,c.X)),Math.Min(a.Z,Math.Min(b.Z,c.Z)));
            var hi=Cell(Math.Max(a.X,Math.Max(b.X,c.X)),Math.Max(a.Z,Math.Max(b.Z,c.Z)));
            Gather(cells,lo,hi,i,a,b,c);
        }
        foreach(var group in groups)Select(group,changed);
        return changed;
    }

    private static void Select(List<Patch> group,List<CurbsideTransit.Stop> changed)
    {
        bool selected=false;
        foreach(var patch in group)
        {
            var stop=patch.Stop;
            Vector3? deck=selected ? null : patch.Fit();
            selected|=deck.HasValue;
            stop.Surveyed=true;
            if(stop.FittedDeck==deck)continue;
            stop.FittedDeck=deck;
            changed.Add(stop);
        }
    }

    private static Vector2I Cell(float x,float z)=>new(Mathf.FloorToInt(x/32f),Mathf.FloorToInt(z/32f));

    private static void Register(Dictionary<Vector2I,List<Patch>> cells,Patch patch)
    {
        var p=patch.Stop.Curb;
        var lo=Cell(p.X-9f,p.Y-9f); var hi=Cell(p.X+9f,p.Y+9f);
        for(int z=lo.Y;z<=hi.Y;z++)
        for(int x=lo.X;x<=hi.X;x++)
        {
            var key=new Vector2I(x,z);
            if(!cells.TryGetValue(key,out var bucket))cells[key]=bucket=new();
            bucket.Add(patch);
        }
    }

    private static void Gather(Dictionary<Vector2I,List<Patch>> cells,Vector2I lo,Vector2I hi,int i,Vector3 a,Vector3 b,Vector3 c)
    {
        for(int z=lo.Y;z<=hi.Y;z++)
        for(int x=lo.X;x<=hi.X;x++)
            if(cells.TryGetValue(new(x,z),out var bucket))Add(bucket,i,a,b,c);
    }

    private static void Add(List<Patch> bucket,int i,Vector3 a,Vector3 b,Vector3 c)
    {
        foreach(var patch in bucket)
        {
            if(patch.LastTriangle==i)continue;
            patch.LastTriangle=i;
            patch.Clip(a,b,c);
        }
    }

    private sealed class Patch(CurbsideTransit.Stop stop)
    {
        internal CurbsideTransit.Stop Stop => stop;
        internal int LastTriangle=-1;
        private readonly List<Vector3> _samples=new();
        private readonly List<(Vector3 A,Vector3 B,Vector3 C)> _faces=new();

        private Vector3 Local(Vector3 v)
        {
            var d=new Vector2(v.X-stop.Curb.X,v.Z-stop.Curb.Y);
            return new(d.Dot(stop.Forward),v.Y,d.Dot(stop.Outward));
        }

        internal void Clip(Vector3 a,Vector3 b,Vector3 c)
        {
            if(Math.Min(a.Y,Math.Min(b.Y,c.Y))>stop.Y+4f || Math.Max(a.Y,Math.Max(b.Y,c.Y))<stop.Y-4f)return;
            Span<Vector3> first=stackalloc Vector3[8];
            Span<Vector3> second=stackalloc Vector3[8];
            first[0]=Local(a); first[1]=Local(b); first[2]=Local(c);
            var lo=first[0].Min(first[1]).Min(first[2]);
            var hi=first[0].Max(first[1]).Max(first[2]);
            if(lo.X>Half+0.1f || hi.X< -Half-0.1f || lo.Z>Depth || hi.Z< -0.2f)return;
            _faces.Add((first[0],first[1],first[2]));
            int n=Cut(first[..3],second,0,-Half,1f);
            n=Cut(second[..n],first,0,Half,-1f);
            n=Cut(first[..n],second,2,0f,1f);
            n=Cut(second[..n],first,2,Depth,-1f);
            if(n<3)return;
            for(int j=0;j<n;j++)_samples.Add(first[j]);
        }

        private static int Cut(ReadOnlySpan<Vector3> input,Span<Vector3> output,int axis,float edge,float sign)
        {
            if(input.IsEmpty)return 0;
            var prev=input[^1];
            float before=(prev[axis]-edge)*sign;
            int count=0;
            foreach(var next in input)
            {
                float after=(next[axis]-edge)*sign;
                if(before*after<0f)output[count++]=prev.Lerp(next,before/(before-after));
                if(after>=0f)output[count++]=next;
                prev=next; before=after;
            }
            return count;
        }

        internal Vector3? Fit()
        {
            if(_samples.Count<3)return null;
            var ties=new List<Vector3>();
            if(!ReadTies(ties))return null;
            var slopes=Slopes();
            float best=float.PositiveInfinity;
            Vector3? chosen=null;
            foreach(float delta in new[]{0f,0.018f,-0.018f,0.04f,-0.04f})
            foreach(float cross in new[]{slopes.Y,0f,-0.02f,0.02f})
            {
                float grade=Math.Clamp(slopes.X+delta,-0.085f,0.085f);
                var deck=Plane(grade,cross);
                float error=TieError(deck,ties);
                if(error>=best)continue;
                chosen=deck; best=error;
            }
            return best<=1f ? chosen : null;
        }

        private bool ReadTies(List<Vector3> ties)
        {
            // The vehicle lane is just inside the curb. Check both ends of the clear through-walk,
            // including the approach slightly beyond the slab, on the actual road mesh.
            for(int along=-6;along<=6;along++)if(!ReadTie(ties,along,-0.14f))return false;
            foreach(float along in new[]{-Half-0.06f,Half+0.06f})
            foreach(float back in new[]{0.95f,1.40f,1.85f})if(!ReadTie(ties,along,back))return false;
            return true;
        }

        private bool ReadTie(List<Vector3> ties,float along,float back)
        {
            float highest=float.NegativeInfinity;
            foreach(var (a,b,c) in _faces)
            {
                var ab=new Vector2(b.X-a.X,b.Z-a.Z); var ac=new Vector2(c.X-a.X,c.Z-a.Z);
                var ap=new Vector2(along-a.X,back-a.Z);
                float det=ab.Cross(ac);
                if(Math.Abs(det)<0.00001f)continue;
                float u=ap.Cross(ac)/det, v=ab.Cross(ap)/det;
                if(u< -0.00001f || v< -0.00001f || u+v>1.00001f)continue;
                highest=Math.Max(highest,a.Y+(b.Y-a.Y)*u+(c.Y-a.Y)*v);
            }
            if(float.IsNegativeInfinity(highest))return false;
            ties.Add(new(along,highest,back));
            return true;
        }

        private static float TieError(Vector3 deck,List<Vector3> ties)
        {
            float worst=0f;
            foreach(var point in ties)
            {
                float gap=deck.X+point.X*deck.Y+point.Z*deck.Z-point.Y;
                float limit=point.Z<0f ? 0.22f : 0.09f;
                worst=Math.Max(worst,Math.Abs(gap)/limit);
            }
            return worst;
        }

        private Vector3 Plane(float grade,float cross)
        {
            float offset=float.NegativeInfinity;
            foreach(var p in _samples)offset=Math.Max(offset,p.Y-grade*p.X-cross*p.Z);
            var earth=stop.EarthCorners;
            float front=Math.Max(earth.X+grade*Half,earth.Y-grade*Half);
            float back=Math.Max(earth.Z+grade*Half,earth.W-grade*Half)-cross*Depth;
            return new(Math.Max(offset,Math.Max(front,back))+FinishLift,grade,cross);
        }

        private Vector2 Slopes()
        {
            var mean=Vector3.Zero;
            foreach(var v in _samples)mean+=v;
            mean/=_samples.Count;
            double xx=0,zz=0,xz=0,xy=0,zy=0;
            foreach(var v in _samples)
            {
                var p=v-mean;
                xx+=p.X*p.X; zz+=p.Z*p.Z; xz+=p.X*p.Z; xy+=p.X*p.Y; zy+=p.Z*p.Y;
            }
            double determinant=xx*zz-xz*xz;
            if(determinant<0.001)return new(stop.Grade,stop.Crossfall);
            return new((float)Math.Clamp((xy*zz-zy*xz)/determinant,-0.085,0.085),
                (float)Math.Clamp((zy*xx-xy*xz)/determinant,-0.02,0.02));
        }
    }
}
