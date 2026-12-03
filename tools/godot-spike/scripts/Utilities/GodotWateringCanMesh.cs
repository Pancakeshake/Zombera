// Shared open watering can, built once from a rolled pail profile, bent handles and a perforated rose.
using System;
using Godot;

namespace Zombera.GodotSpike;

internal static class GodotWateringCanMesh
{
    public static readonly Vector3 Rose = new(.57f,.435f,.024f);
    private static readonly Vector3 RoseAxis = new Vector3(1f,.095f,.18f).Normalized();
    private static readonly Vector3 RoseAcross = RoseAxis.Cross(Vector3.Up).Normalized();
    private static readonly Vector3 RoseUp = RoseAcross.Cross(RoseAxis).Normalized();
    private const float BodyX = -.135f;

    public static Vector3 Perforation(int number)
    {
        float angle = number * Mathf.Tau / 5f;
        return Rose + (RoseAcross * Mathf.Cos(angle) + RoseUp * Mathf.Sin(angle)) * .032f;
    }

    public static ArrayMesh Build()
    {
        var enamel = (ShaderMaterial)GD.Load<ShaderMaterial>("res://assets/shared_surface_library/Metal/painted_metal/painted_metal.tres").Duplicate();
        enamel.SetShaderParameter("tint", new Color("79968b"));
        enamel.SetShaderParameter("tile_metres", .78f);
        using var shell = Begin(enamel);
        BodyBand(shell,.006f,.205f,.034f,.222f);
        BodyBand(shell,.034f,.222f,.265f,.229f);
        BodyBand(shell,.265f,.229f,.344f,.198f);
        Band(shell,new Vector3(.014f,.096f,0),new Vector3(.235f,.226f,.006f),.076f,.052f);
        Band(shell,new Vector3(.235f,.226f,.006f),Rose-RoseAxis*.065f,.052f,.025f);
        var mesh = shell.Commit();

        var rolled = new StandardMaterial3D { AlbedoColor=new Color("b6c2b9"), Metallic=.48f, Roughness=.36f };
        using var trim = Begin(rolled);
        BodyBand(trim,.00f,.207f,.015f,.217f);
        BodyBand(trim,.015f,.217f,.024f,.219f);
        BodyBand(trim,.104f,.226f,.112f,.230f);
        BodyBand(trim,.112f,.230f,.121f,.226f);
        BodyBand(trim,.216f,.229f,.224f,.233f);
        BodyBand(trim,.224f,.233f,.232f,.229f);
        BodyBand(trim,.338f,.201f,.350f,.204f);
        BodyBand(trim,.350f,.204f,.355f,.194f);
        BodyBand(trim,.355f,.194f,.343f,.188f);
        AddHandles(trim);
        Band(trim,Rose-RoseAxis*.077f,Rose-RoseAxis*.023f,.026f,.068f);
        Band(trim,Rose-RoseAxis*.023f,Rose,.068f,.065f);
        Disk(trim,Rose,RoseAxis,.065f);
        trim.Commit(mesh);

        var lining = new StandardMaterial3D { AlbedoColor=new Color("3b4947"), Metallic=.30f, Roughness=.57f,
            CullMode=BaseMaterial3D.CullModeEnum.Disabled };
        using var inside = Begin(lining);
        BodyBand(inside,.344f,.188f,.273f,.211f);
        BodyBand(inside,.273f,.211f,.069f,.206f);
        Disk(inside,new Vector3(BodyX,.070f,0),Vector3.Up,.206f,.77f);
        Disk(inside,Rose + RoseAxis*.0012f,RoseAxis,.006f);
        for (int i=0;i<5;i++) Disk(inside,Perforation(i)+RoseAxis*.0012f,RoseAxis,.0075f);
        inside.Commit(mesh);
        return mesh;
    }

    private static SurfaceTool Begin(Material material)
    {
        var result = new SurfaceTool();
        result.Begin(Mesh.PrimitiveType.Triangles);
        result.SetMaterial(material);
        return result;
    }

    private static void AddHandles(SurfaceTool surface)
    {
        var last = new Vector3(BodyX-.205f,.307f,.015f);
        for (int i=1; i<=18; i++)
        {
            float a=Mathf.Pi*i/18;
            var next=new Vector3(BodyX-.205f*Mathf.Cos(a),.307f+.249f*Mathf.Sin(a),.015f);
            Band(surface,last,next,.014f,.014f,segments:10);
            last=next;
        }
        last=new Vector3(BodyX-.188f,.302f,0);
        for (int i=1; i<=14; i++)
        {
            float a=Mathf.Pi*i/14;
            var next=new Vector3(BodyX-.188f-.145f*Mathf.Sin(a),.205f+.097f*Mathf.Cos(a),0);
            Band(surface,last,next,.015f,.015f,segments:10);
            last=next;
        }
    }

    private static void BodyBand(SurfaceTool s,float y0,float r0,float y1,float r1)
    {
        Band(s,new Vector3(BodyX,y0,0),new Vector3(BodyX,y1,0),r0,r1,.77f,40);
    }

    private static void Band(SurfaceTool s,Vector3 bottom,Vector3 top,float lower,float upper,float flatten=1f,int segments=24)
    {
        var delta=top-bottom;
        var axis=delta.Normalized();
        var x=axis.Cross(MathF.Abs(axis.Z)<.9f ? Vector3.Back : Vector3.Up).Normalized();
        var z=x.Cross(axis);
        float slope=(lower-upper)/delta.Length();
        for (int i=0;i<segments;i++)
        {
            float a=Mathf.Tau*i/segments, b=Mathf.Tau*(i+1)/segments;
            var ra=x*Mathf.Cos(a)+z*(Mathf.Sin(a)*flatten);
            var rb=x*Mathf.Cos(b)+z*(Mathf.Sin(b)*flatten);
            var na=(x*Mathf.Cos(a)+z*(Mathf.Sin(a)/flatten)+axis*slope).Normalized();
            var nb=(x*Mathf.Cos(b)+z*(Mathf.Sin(b)/flatten)+axis*slope).Normalized();
            var loA=bottom+ra*lower; var loB=bottom+rb*lower;
            var hiA=top+ra*upper; var hiB=top+rb*upper;
            Vertex(s,loA,na); Vertex(s,loB,nb); Vertex(s,hiA,na);
            Vertex(s,loB,nb); Vertex(s,hiB,nb); Vertex(s,hiA,na);
        }
    }

    private static void Disk(SurfaceTool s,Vector3 centre,Vector3 normal,float radius,float flatten=1f)
    {
        var x=normal.Cross(MathF.Abs(normal.Z)<.9f ? Vector3.Back : Vector3.Up).Normalized();
        var z=x.Cross(normal)*flatten;
        for(int i=0;i<24;i++)
        {
            float a=Mathf.Tau*i/24, b=Mathf.Tau*(i+1)/24;
            Vertex(s,centre,normal);
            Vertex(s,centre+(x*Mathf.Cos(a)+z*Mathf.Sin(a))*radius,normal);
            Vertex(s,centre+(x*Mathf.Cos(b)+z*Mathf.Sin(b))*radius,normal);
        }
    }

    private static void Vertex(SurfaceTool surface,Vector3 position,Vector3 normal)
    {
        surface.SetNormal(normal);
        surface.SetTangent(new Plane(normal.Cross(MathF.Abs(normal.Z)<.9f ? Vector3.Back : Vector3.Up).Normalized(),1));
        surface.SetUV(new Vector2(position.X+position.Z,position.Y));
        surface.AddVertex(position);
    }
}
