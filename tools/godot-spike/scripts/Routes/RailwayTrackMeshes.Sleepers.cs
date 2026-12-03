// Shared timber sleeper and close-range steel tie-plate/fastener prototypes, placed by track chainage.
using Godot;
using System.Collections.Generic;

namespace Zombera.GodotSpike;

internal sealed partial class RailwayTrackMeshes
{
    internal RailwayTrackMeshes()
    {
        _timber=BuildSleeper(GD.Load<Material>(Library+"Timber/rough_wood/rough_wood_rail.tres"));
        _fasteners=BuildFastenings(_steel);
    }

    private void AddFastenings(Node3D tile,List<Transform3D> sleepers)
    {
        // Visibility ranges use the batch center. Keep near detail visible beside either end of a 256 m tile.
        const float batchSize=32f;
        var batches=new Dictionary<Vector2I,List<Transform3D>>();
        foreach(var tie in sleepers)
        {
            var key=(Vector2I)(new Vector2(tie.Origin.X,tie.Origin.Z)/batchSize).Floor();
            if(!batches.TryGetValue(key,out var group))batches[key]=group=new();
            group.Add(tie);
        }
        foreach(var (key,group) in batches)
            AddInstances(tile,$"RailFastenings_{key.X}_{key.Y}",_fasteners,group,85f);
    }

    private static Mesh BuildSleeper(Material timber)
    {
        // An octagonal end grain keeps the sawn flat seat and eases the four exposed timber arrises.
        Vector2[] section={new(-.112f,-.085f),new(-.125f,-.072f),new(-.125f,.047f),
            new(-.106f,.065f),new(.106f,.065f),new(.125f,.047f),new(.125f,-.072f),new(.112f,-.085f)};
        using var surface=new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        for(int i=0;i<section.Length;i++)
        {
            var a=section[i]; var b=section[(i+1)%section.Length];
            var p=new Vector3(-1.30f,a.Y,a.X); var q=new Vector3(-1.30f,b.Y,b.X);
            var advance=Vector3.Right*2.60f;
            Face(p,q,p+advance);
            Face(q,q+advance,p+advance);
            Face(new Vector3(-1.30f,0,0),q,p);
            Face(new Vector3(1.30f,0,0),p+advance,q+advance);
        }
        surface.SetMaterial(timber);
        return surface.Commit();

        void Face(Vector3 a,Vector3 b,Vector3 c)
        {
            var normal=(b-a).Cross(c-a).Normalized();
            // Winding in Godot is clockwise viewed from the exterior.
            foreach(var p in new[]{a,c,b})
            {
                surface.SetNormal(normal);
                var tangent=Mathf.Abs(normal.X)>.9f ? Vector3.Back : Vector3.Right;
                surface.SetTangent(new Plane(tangent,1f));
                surface.SetUV(new Vector2(p.Z,p.X));
                surface.AddVertex(p);
            }
        }
    }

    private static Mesh BuildFastenings(Material steel)
    {
        using var surface=new SurfaceTool();
        using var block=new BoxMesh { Size=Vector3.One };
        surface.Begin(Mesh.PrimitiveType.Triangles);
        surface.SetMaterial(steel);
        foreach(float rail in new[]{-HalfRailCenters,HalfRailCenters})
        {
            // Top of sleeper is 0.140 m above ballast. The 12 mm plate bears the rail foot at 0.150 m.
            Box(new(rail,.071f,0),new(.32f,.012f,.19f));
            foreach(float side in new[]{-1f,1f})
            {
                float stagger=side*.044f;
                Box(new(rail+side*.090f,.098f,stagger),new(.069f,.031f,.042f));
                Box(new(rail+side*.119f,.096f,stagger),new(.035f,.040f,.042f));
            }
        }
        return surface.Commit();

        void Box(Vector3 center,Vector3 size)=>
            surface.AppendFrom(block,0,new Transform3D(Basis.FromScale(size),center));
    }
}
