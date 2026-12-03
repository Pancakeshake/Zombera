// Modular coping and warning nosing face the track. Paired handrails follow the surveyed access stair.
using Godot;

namespace Zombera.GodotSpike;

internal sealed class RailwayPlatformFittings
{
    private const string Library="res://assets/shared_surface_library/";
    private readonly Material _concrete=GD.Load<Material>(Library+"Ground/sidewalk_concrete/sidewalk_concrete.tres");
    private readonly Material _tube=GD.Load<Material>(Library+"Metal/galvanised/galvanised_fence.tres");
    private readonly Material _warning;

    internal RailwayPlatformFittings()
    {
        var material=(ShaderMaterial)GD.Load<ShaderMaterial>(Library+"Metal/painted_metal/painted_metal.tres").Duplicate();
        material.SetShaderParameter("tint",new Color("dcbe5a"));
        _warning=material;
    }

    internal void AddTo(Node3D parent,GodotRailway.Station station)
    {
        var mesh=new ArrayMesh();
        using var box=new BoxMesh {Size=Vector3.One};
        using var tube=new CylinderMesh {TopRadius=.024f,BottomRadius=.024f,Height=1f,RadialSegments=8,Rings=0};
        using var surface=new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        surface.SetMaterial(_concrete);
        Box(new(0,.35f,0),new(4.2f,1.15f,24f));
        Box(new(0,-.7f,0),new(4.14f,2.5f,23.95f));
        float foot=station.Foot.Y-station.Position.Y, rise=.925f-foot;
        int steps=Mathf.Max(1,Mathf.CeilToInt(rise/.17f));
        float tread=3.5f/steps;
        for(int i=0;i<steps;i++)
        {
            float height=rise*(i+1)/steps;
            Box(new(5.6f-(i+.5f)*tread,foot+height*.5f-.08f,0),new(tread,height+.16f,2.4f));
        }
        for(int i=0;i<12;i++)
            surface.AppendFrom(box,0,new Transform3D(Basis.FromScale(new Vector3(.46f,.12f,1.988f)),
                new Vector3(-1.89f,.873f,-11f+2f*i)));
        surface.Commit(mesh);
        surface.Clear(); surface.Begin(Mesh.PrimitiveType.Triangles); surface.SetMaterial(_warning);
        for(int i=0;i<12;i++)
            surface.AppendFrom(box,0,new Transform3D(Basis.FromScale(new Vector3(.105f,.009f,1.988f)),
                new Vector3(-1.78f,.936f,-11f+2f*i)));
        surface.Commit(mesh);
        surface.Clear(); surface.Begin(Mesh.PrimitiveType.Triangles); surface.SetMaterial(_tube);
        Box(new(0,3.45f,0),new(3.8f,.18f,14f));
        for(int z=-5;z<=5;z+=5)Box(new(0,2.15f,z),new(.24f,2.5f,.24f));
        foreach(float z in new[]{-1.08f,1.08f})
        {
            var high=new Vector3(2.1f,1.875f,z);
            var low=new Vector3(5.60f,foot+.95f,z);
            Rod(high-Vector3.Right*.28f,high); Rod(high,low); Rod(low,low+Vector3.Right*.28f);
            foreach(float t in new[]{.05f,.50f,.95f})
            {
                var head=high.Lerp(low,t);
                Rod(head-Vector3.Up*1.13f,head);
            }
        }
        surface.Commit(mesh);
        var local=station.StructureBasis;
        parent.AddChild(new MeshInstance3D {Name="BoardingEdgeAndRails",Mesh=mesh,VisibilityRangeEnd=210f,
            Transform=new Transform3D(local,station.Position)});

        void Rod(Vector3 a,Vector3 b)
        {
            var span=b-a;
            var axis=new Basis(new Quaternion(Vector3.Up,span.Normalized())).ScaledLocal(new(1f,span.Length(),1f));
            surface.AppendFrom(tube,0,new Transform3D(axis,(a+b)*.5f));
        }

        void Box(Vector3 p,Vector3 size)=>
            surface.AppendFrom(box,0,new Transform3D(Basis.FromScale(size),p));
    }
}
