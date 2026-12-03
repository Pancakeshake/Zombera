// Batches metrically tiled paved and gravel approaches with the streamed road mesh.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike;

internal sealed partial class ResidentialStreetAccess
{
    internal void AddPaving(ArrayMesh mesh,Vector2 focus,float radius)
    {
        using var asphalt=new SurfaceTool();
        using var gravel=new SurfaceTool();
        using var paths=new SurfaceTool();
        paths.Begin(Mesh.PrimitiveType.Triangles);
        asphalt.Begin(Mesh.PrimitiveType.Triangles);
        gravel.Begin(Mesh.PrimitiveType.Triangles);
        int hard=0,loose=0,walks=0;
        _shoulderCount=0;
        foreach(var run in Runs)
        {
            if(run.Mouth.DistanceSquaredTo(focus)>radius*radius)continue;
            if(!run.Vehicle){EmitStrip(paths,run);walks++;continue;}
            bool sealedDrive=(BuildingKitMatcher.SpatialHash(run.Start.X,run.Start.Y)&3u)!=0;
            EmitStrip(sealedDrive?asphalt:gravel,run,gravel);
            if(sealedDrive)hard++;else loose++;
        }
        if(walks>0)Finish(paths,mesh,"res://assets/shared_surface_library/Ground/sidewalk_concrete/sidewalk_concrete.tres");
        if(hard>0)Finish(asphalt,mesh,"res://assets/shared_surface_library/Ground/asphalt/asphalt_crossing.tres");
        if(loose>0||_shoulderCount>0)Finish(gravel,mesh,"res://assets/shared_surface_library/Ground/gravel/gravel_rail.tres");
    }

    private void EmitStrip(SurfaceTool st,Run run,SurfaceTool shoulder=null)
    {
        bool fitted=FitsByBuilding.TryGetValue(FitKey(run),out var fit);
        if(run.Vehicle && fitted)
        {
            EmitPavingLane(st,run,fit,true,-1f,0f,shoulder);
            EmitPavingLane(st,run,fit,true,0f,1f,shoulder);
        }
        else EmitPavingLane(st,run,fit,fitted,-1f,1f,shoulder);
    }

    private void EmitPavingLane(SurfaceTool st,Run run,SurfaceFit fit,bool fitted,float leftOffset,float rightOffset,SurfaceTool shoulder)
    {
        var across=run.Across*run.HalfWidth;
        float depth=run.Vehicle?0f:1.48f;
        var left=run.Start+across*leftOffset;var right=run.Start+across*rightOffset;
        var leftEnd=run.Mouth+across*leftOffset+run.Out*(fitted?fit.At(leftOffset).X:depth);
        var rightEnd=run.Mouth+across*rightOffset+run.Out*(fitted?fit.At(rightOffset).X:depth);
        if(run.Vehicle&&fitted)
        {
            // A triangle spanning both grades would steepen the last part of the actual parking stall.
            var leftBreak=left.MoveToward(leftEnd,BayLength);var rightBreak=right.MoveToward(rightEnd,BayLength);
            EmitPavingSection(st,run,fit,fitted,left,right,leftBreak,rightBreak,leftOffset,rightOffset,shoulder);
            left=leftBreak;right=rightBreak;
        }
        EmitPavingSection(st,run,fit,fitted,left,right,leftEnd,rightEnd,leftOffset,rightOffset,shoulder);
    }

    private void EmitPavingSection(SurfaceTool st,Run run,SurfaceFit fit,bool fitted,Vector2 leftStart,Vector2 rightStart,
        Vector2 leftEnd,Vector2 rightEnd,float leftOffset,float rightOffset,SurfaceTool shoulder)
    {
        float length=MathF.Max(leftStart.DistanceTo(leftEnd),rightStart.DistanceTo(rightEnd));
        int n=(int)MathF.Ceiling(length/1.25f);
        var left=leftStart;var right=rightStart;
        for(int i=1;i<=n;i++)
        {
            var nextLeft=leftStart.Lerp(leftEnd,(float)i/n);var nextRight=rightStart.Lerp(rightEnd,(float)i/n);
            Vertex(st,left,run,fit,fitted);Vertex(st,right,run,fit,fitted);Vertex(st,nextRight,run,fit,fitted);
            Vertex(st,left,run,fit,fitted);Vertex(st,nextRight,run,fit,fitted);Vertex(st,nextLeft,run,fit,fitted);
            if(fitted&&leftOffset==-1f)AddPavingEdge(st,left,nextLeft,run,fit,shoulder,-1);
            if(fitted&&rightOffset==1f)AddPavingEdge(st,nextRight,right,run,fit,shoulder,1);
            left=nextLeft;right=nextRight;
        }
    }

    private void Vertex(SurfaceTool st,Vector2 p,Run run,SurfaceFit fit,bool fitted)
    {
        st.SetUV(p);
        st.AddVertex(new Vector3(p.X,HeightOnStrip(run,fit,fitted,p),p.Y));
    }

    private void AddPavingEdge(SurfaceTool st,Vector2 a,Vector2 b,Run run,SurfaceFit fit,SurfaceTool shoulder,int side)
    {
        float ay=HeightOnStrip(run,fit,true,a),by=HeightOnStrip(run,fit,true,b);
        if(shoulder!=null && run.Vehicle)
        {
            AddShoulder(shoulder,a,b,ay,by,run,side);
            return;
        }
        float ga=Ground(a)-.04f,gb=Ground(b)-.04f;
        if(ay-ga<.14f&&by-gb<.14f)return;
        var topA=new Vector3(a.X,ay,a.Y);var topB=new Vector3(b.X,by,b.Y);
        var baseA=new Vector3(a.X,ga,a.Y);var baseB=new Vector3(b.X,gb,b.Y);
        st.SetUV(a);st.AddVertex(topA);st.SetUV(b);st.AddVertex(topB);st.SetUV(a+Vector2.Down*(ay-ga));st.AddVertex(baseA);
        st.SetUV(a+Vector2.Down*(ay-ga));st.AddVertex(baseA);st.SetUV(b);st.AddVertex(topB);st.SetUV(b+Vector2.Down*(by-gb));st.AddVertex(baseB);
    }

    internal float HeightOnStrip(Run run,SurfaceFit fit,bool fitted,Vector2 p)
    {
        float y=Ground(p)+.052f;
        if(!run.Vehicle && DoorHeights.TryGetValue(run.Building,out float entryY))
        {
            float lead=Math.Clamp((p-run.Start).Dot(run.Along)/1.4f,0f,1f);
            y=Mathf.Lerp(entryY+.005f,y,lead);
        }
        if(!fitted)return y;
        float depth=(p-run.Mouth).Dot(run.Out);
        var edge=fit.At((p-run.Mouth).Dot(run.Across)/run.HalfWidth);
        float distanceFromWalk=MathF.Max(0f,depth-edge.X);
        float approach=MathF.Max(0f,run.Start.DistanceTo(run.Mouth)-edge.X-BayLength);
        float seam=edge.Y+.004f;
        if(!run.Vehicle)
        {
            float rise=.15f*MathF.Min(distanceFromWalk,approach)+.08f*MathF.Max(0f,distanceFromWalk-approach);
            return Math.Clamp(y,seam-rise,seam+rise);
        }
        // Anchor both grades. Clamping each terrain sample separately can still leave a hump between samples.
        float lateral=(p-run.Mouth).Dot(run.Across);
        var grade=_parkingGrades[run.Building];
        float front=grade.Front.X+grade.Front.Y*lateral, back=grade.Back.X+grade.Back.Y*lateral;
        if(distanceFromWalk<approach)return Mathf.Lerp(seam,front,distanceFromWalk/approach);
        return Mathf.Lerp(front,back,Math.Clamp((distanceFromWalk-approach)/BayLength,0f,1f));
    }

    private static void Finish(SurfaceTool st,ArrayMesh mesh,string path)
    {
        st.SetMaterial(GD.Load<Material>(path));
        st.GenerateNormals();st.GenerateTangents();st.Commit(mesh);
    }

    internal void GetOpenings(Vector2 a,Vector2 b,float clearanceMeters,List<Vector2> cuts)
    {
        cuts.Clear();
        var lo=Key(a.Min(b));var hi=Key(a.Max(b));
        for(int z=lo.Y;z<=hi.Y;z++)
        for(int x=lo.X;x<=hi.X;x++)
            if(_grid.TryGetValue(new(x,z),out var plans)) CollectCuts(plans,a,b,clearanceMeters,cuts);
        cuts.Sort((x,y)=>x.X.CompareTo(y.X));
        int count=0;
        for(int index=0;index<cuts.Count;index++)
        {
            var next=cuts[index];
            if(count==0||next.X>cuts[count-1].Y)cuts[count++]=next;
            else cuts[count-1]=new(cuts[count-1].X,MathF.Max(cuts[count-1].Y,next.Y));
        }
        if(count<cuts.Count)cuts.RemoveRange(count,cuts.Count-count);
    }

    private static void CollectCuts(List<Run> runs,Vector2 a,Vector2 b,float padding,List<Vector2> cuts)
    {
        foreach(var run in runs)
        {
            var d=b-a;var offset=a-run.Start;
            float begin=0f,end=1f;
            if(!Clip(offset.Dot(run.Along),d.Dot(run.Along),-padding,run.Start.DistanceTo(run.Mouth)+padding,ref begin,ref end))continue;
            if(Clip(offset.Dot(run.Across),d.Dot(run.Across),-run.HalfWidth-padding,run.HalfWidth+padding,ref begin,ref end))
                cuts.Add(new(begin,end));
        }
    }

    private static bool Clip(float p,float velocity,float min,float max,ref float begin,ref float end)
    {
        if(MathF.Abs(velocity)<.00001f)return p>=min&&p<=max;
        float a=(min-p)/velocity,b=(max-p)/velocity;
        begin=MathF.Max(begin,MathF.Min(a,b));end=MathF.Min(end,MathF.Max(a,b));
        return end>begin;
    }
}
