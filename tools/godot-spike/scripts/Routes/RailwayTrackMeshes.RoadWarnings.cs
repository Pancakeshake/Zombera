// Passive crossbucks and give-way bars use the approaching left-hand lane and measured road crossfall.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike;

internal sealed partial class RailwayTrackMeshes
{
    private Mesh _warningSign;
    private Mesh _giveWayPaint;

    internal sealed partial class Tile
    {
        internal readonly List<Transform3D> RoadWarnings = new(), YieldBars = new();

        private void AddRoadWarnings(GodotRailway.RoadEncounter crossing)
        {
            if (crossing.Warnings == null) return;
            foreach (var w in crossing.Warnings)
            {
                if (!float.IsFinite(w.Inner.Y) || !float.IsFinite(w.Outer.Y)) continue;
                var forward = new Vector3(w.Travel.X,0,w.Travel.Y);
                var right = Vector3.Up.Cross(forward);
                var p = w.Post.Position;
                if (!float.IsFinite(w.Post.Y))
                {
                    float y = _ground(p.X,p.Y);
                    if (MathF.Abs(y - w.Outer.Y) < 2.4f)
                        RoadWarnings.Add(new(new Basis(right,Vector3.Up,forward),new Vector3(p.X,y,p.Y)-_origin));
                }
                if (crossing.Dirt) continue;
                var a = new Vector3(w.Inner.Position.X,w.Inner.Y+0.026f,w.Inner.Position.Y) - _origin;
                var b = new Vector3(w.Outer.Position.X,w.Outer.Y+0.026f,w.Outer.Position.Y) - _origin;
                var band = b-a;
                int dashes = Math.Max(2,Mathf.RoundToInt(band.Length()/0.90f));
                for (int i=0;i<dashes;i++)
                {
                    var basis = new Basis(-band*(0.64f/dashes), Vector3.Up*0.01f, forward*0.30f);
                    YieldBars.Add(new(basis,a+band*((i+0.5f)/dashes)));
                }
            }
        }
    }

    private void UploadRoadWarnings(Tile batch,Node3D tile)
    {
        if (batch.RoadWarnings.Count == 0 && batch.YieldBars.Count == 0) return;
        _warningSign ??= BuildRoadWarning();
        _giveWayPaint ??= CreateYieldPaint();
        AddInstances(tile,"RailCrossbucks",_warningSign,batch.RoadWarnings,280f);
        AddInstances(tile,"RailGiveWayBars",_giveWayPaint,batch.YieldBars,150f);
    }

    private static Mesh CreateYieldPaint()
    {
        // Share the actual asphalt micro-normal so paint follows the existing road surface texture.
        var pavement=GD.Load<ShaderMaterial>(Library+"Ground/asphalt/asphalt_crossing.tres");
        var paint = new StandardMaterial3D { AlbedoColor = new Color(0.80f,0.79f,0.73f), Roughness=0.83f,
            NormalEnabled=true, NormalScale=0.20f, NormalTexture=(Texture2D)pavement.GetShaderParameter("surface_normal") };
        return new BoxMesh { Size=Vector3.One,Material=paint };
    }

    private static Mesh BuildRoadWarning()
    {
        var post = GD.Load<Material>(Library+"Metal/galvanised/galvanised_fence.tres");
        var coated = GD.Load<ShaderMaterial>(Library+"Metal/painted_metal/painted_metal_fence.tres");
        var red = (ShaderMaterial)coated.Duplicate();
        red.SetShaderParameter("finish",new Color(160f/255f,50f/255f,40f/255f));
        var mesh = new ArrayMesh();
        using var unit = new BoxMesh { Size=Vector3.One };
        using var back = Tool(post); using var face = Tool(coated); using var edge = Tool(red);
        Box(back,new(0,1.29f,0),new(0.075f,2.92f,0.08f),0);
        for(int k=-1;k<=1;k+=2)
        {
            float angle=k*0.46f;
            var center=new Vector3(0,2.30f,-0.065f+k*0.012f);
            Box(face,center,new(1.48f,0.155f,0.038f),angle);
            foreach(int end in new[]{-1,1})
                Box(edge,center+new Vector3(Mathf.Cos(angle),Mathf.Sin(angle),0)*end*0.59f+Vector3.Forward*0.022f,
                    new(0.13f,0.151f,0.014f),angle);
        }
        Triangle(edge,0.69f,1.60f,-0.080f);
        Triangle(face,0.50f,1.60f,-0.085f);
        back.Commit(mesh); face.Commit(mesh); edge.Commit(mesh);
        return mesh;

        static SurfaceTool Tool(Material m)
        {var st=new SurfaceTool(); st.Begin(Mesh.PrimitiveType.Triangles); st.SetMaterial(m); return st;}
        void Box(SurfaceTool st,Vector3 p,Vector3 size,float angle)
        {
            var rotation=new Basis(Vector3.Back,angle);
            st.AppendFrom(unit,0,new Transform3D(new Basis(rotation.X*size.X,rotation.Y*size.Y,rotation.Z*size.Z),p));
        }
        static void Triangle(SurfaceTool st,float width,float y,float z)
        {
            foreach(var xy in new[]{new Vector2(-0.5f,0.29f),new Vector2(0,-0.58f),new Vector2(0.5f,0.29f)})
            {
                st.SetNormal(Vector3.Forward); st.SetTangent(new Plane(Vector3.Right,1));
                st.SetUV(xy+Vector2.One*0.5f); st.AddVertex(new Vector3(xy.X*width,y+xy.Y*width,z));
            }
        }
    }
}
