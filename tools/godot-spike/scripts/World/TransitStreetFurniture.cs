// Reusable bus flags, timber seats and cantilever shelters assembled from registered surface-library materials.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike;

internal sealed class TransitStreetFurniture
{
    internal readonly record struct Part(string Name,Mesh Mesh,float Along,float Back,float Scale,bool AtShelter,bool OnDeck=false)
    {
        internal bool Fits(CurbsideTransit.Stop stop) => !AtShelter || Covered(stop);
        internal Transform3D Placement(CurbsideTransit.Stop stop)
        {
            var p=stop.Point(Along,Back);
            var along=new Vector3(stop.Forward.X,OnDeck ? stop.Deck.Y : 0f,stop.Forward.Y);
            var back=new Vector3(stop.Outward.X,OnDeck ? stop.Deck.Z : 0f,stop.Outward.Y);
            var basis=new Basis(along,Vector3.Up,back);
            return new Transform3D(basis.Scaled(Vector3.One*Scale),new Vector3(p.X,stop.Height(Along,Back),p.Y));
        }
    }

    internal readonly List<Part> Parts = new();
    private readonly Material _steel, _wood, _blue, _cream, _teal;
    private readonly Dictionary<Material,SurfaceTool> _surfaces=new();

    internal TransitStreetFurniture(ZomberaAssetPaths paths)
    {
        _steel=GD.Load<Material>("res://assets/shared_surface_library/Metal/steel_plate/steel_plate_rail.tres");
        _wood=GD.Load<Material>("res://assets/shared_surface_library/Timber/rough_wood/rough_wood_rail.tres");
        var paint=GD.Load<ShaderMaterial>("res://assets/shared_surface_library/Metal/painted_metal/painted_metal.tres");
        _blue=Tint(paint,new Color("3c5a8c"));
        _cream=Tint(paint,new Color("ebe8e1"));
        _teal=Tint(paint,new Color("2c7878"));
        Parts.Add(new("BusStopFlags",BuildFlag(),4.4f,0.50f,1f,false));
        Parts.Add(new("BusStopTactilePanels",BuildBoardingIndicators(Tint(paint,new Color("dcbe5a"))),-2.4f,0.49f,1f,false,true));
        Parts.Add(new("BusStopBenches",BuildBench(),-0.48f,3.74f,1f,false));
        Parts.Add(new("BusStopShelters",BuildShelter(),-0.48f,3.78f,1f,true));
        var asset=GodotPackGlbCache.TryLoadGrounded("urban-packs","road_props/sm_trashcanbase.glb",paths);
        if(asset is { } bin && bin.Bounds.Size.Y>0.01f)
            Parts.Add(new("BusStopBins",bin.Mesh,2.45f,3.74f,0.78f/bin.Bounds.Size.Y,true));
    }

    private static Material Tint(ShaderMaterial material,Color color)
    {
        var copy=(ShaderMaterial)material.Duplicate();
        copy.SetShaderParameter("tint",color);
        return copy;
    }

    private Mesh BuildFlag()
    {
        Box(_steel,0f,1.18f,0f,0.075f,2.65f,0.075f);
        Box(_cream,0f,2.27f,0f,0.68f,0.86f,0.075f);
        Box(_blue,0f,2.27f,0f,0.63f,0.80f,0.082f);
        foreach(int side in new[]{-1,1})
        {
            float z=side*0.05f;
            Box(_cream,0f,2.29f,z,0.39f,0.43f,0.013f);
            Box(_blue,0f,2.35f,z+side*0.011f,0.30f,0.15f,0.012f);
            Box(_cream,0f,2.35f,z+side*0.021f,0.018f,0.15f,0.009f);
            foreach(float x in new[]{-0.14f,0.14f})
            {
                Box(_cream,x,2.055f,z,0.066f,0.068f,0.014f);
                Box(_blue,x,2.16f,z+side*0.011f,0.048f,0.028f,0.012f);
            }
            Box(_cream,0f,1.955f,z,0.39f,0.025f,0.013f);
        }
        // Protective timetable case below the flag, reachable from the boarding strip.
        Box(_steel,0f,1.28f,0.055f,0.31f,0.45f,0.05f);
        Box(_cream,0f,1.28f,0.055f,0.27f,0.40f,0.06f);
        for(int i=0;i<5;i++) Box(_blue,-0.018f,1.40f-i*0.049f,0.019f,0.18f,0.009f,0.01f);
        return Finish();
    }

    private Mesh BuildBench()
    {
        foreach(float x in new[]{-0.77f,0.77f})
        {
            Box(_steel,x,0.14f,0.055f,0.095f,0.56f,0.12f);
            Box(_steel,x,0.40f,0f,0.095f,0.075f,0.58f);
            Box(_steel,x,0.63f,0.245f,0.075f,0.58f,0.062f);
            Box(_steel,x,0.55f,-0.15f,0.050f,0.20f,0.045f);
            Box(_steel,x,0.65f,0f,0.06f,0.038f,0.35f);
        }
        for(int i=0;i<4;i++) Box(_wood,0f,0.46f,-0.20f+i*0.13f,1.92f,0.055f,0.105f);
        for(int i=0;i<3;i++) Box(_wood,0f,0.67f+i*0.096f,0.207f,1.92f,0.078f,0.055f);
        return Finish();
    }

    private static Mesh BuildBoardingIndicators(Material material)
    {
        // Three flush-mounted, contrasting steel warning tiles mark the door position at the kerb.
        // Each truncated dome is only 5 mm high, so the landing remains traversable.
        using var sheet=new BoxMesh { Size=new Vector3(.448f,.004f,.448f) };
        using var dome=new CylinderMesh { TopRadius=.012f,BottomRadius=.020f,Height=.005f,
            RadialSegments=8,Rings=0,CapBottom=false };
        using var surface=new SurfaceTool();
        surface.Begin(Mesh.PrimitiveType.Triangles);
        surface.SetMaterial(material);
        for(int tile=-1;tile<=1;tile++)
        {
            float x=tile*.453f;
            surface.AppendFrom(sheet,0,new Transform3D(Basis.Identity,new Vector3(x,.003f,0)));
            AddStuds(x);
        }
        return surface.Commit();

        void AddStuds(float x)
        {
            for(int i=0;i<7;i++)
            for(int j=0;j<7;j++)
                surface.AppendFrom(dome,0,new Transform3D(Basis.Identity,new Vector3(x+(i-3)*.06f,.0075f,(j-3)*.06f)));
        }
    }

    private Mesh BuildShelter()
    {
        foreach(float x in new[]{-1.83f,0f,1.83f})
        {
            Box(_teal,x,1.15f,0.51f,0.088f,2.68f,0.105f);
            Box(_steel,x,2.39f,0f,0.074f,0.10f,1.55f);
        }
        Box(_teal,0f,2.48f,0f,4.25f,0.115f,1.62f);
        Box(_cream,0f,2.42f,-0.80f,4.25f,0.095f,0.038f);
        // Gapped slats admit light at seated eye level while giving the bench a windbreak.
        for(int i=0;i<12;i++) Box(_wood,0f,0.60f+i*0.114f,0.53f,3.78f,0.069f,0.045f);
        Box(_steel,0f,2.02f,0.53f,3.85f,0.07f,0.06f);
        return Finish();
    }

    private void Box(Material material,float x,float y,float z,float width,float height,float depth)
    {
        if(!_surfaces.TryGetValue(material,out var surface))
        {
            surface=new SurfaceTool();
            surface.Begin(Mesh.PrimitiveType.Triangles);
            surface.SetMaterial(material);
            _surfaces.Add(material,surface);
        }
        using var part=new BoxMesh { Size=new Vector3(width,height,depth) };
        surface.AppendFrom(part,0,new Transform3D(Basis.Identity,new Vector3(x,y,z)));
    }

    private ArrayMesh Finish()
    {
        var mesh=new ArrayMesh();
        foreach(var (material,surface) in _surfaces)
        {
            surface.SetMaterial(material);
            surface.Commit(mesh);
            surface.Dispose();
        }
        _surfaces.Clear();
        return mesh;
    }

    private static bool Covered(CurbsideTransit.Stop s) => s.Urban &&
        (s.Name.EndsWith(" Central",StringComparison.OrdinalIgnoreCase) || s.SiteIndex%3!=0);

    internal void Build(Node3D tile,List<CurbsideTransit.Stop> stops)
    {
        foreach (var part in Parts)
        {
            int count=0;
            foreach (var stop in stops) if (part.Fits(stop)) count++;
            if(count==0)continue;
            var mm=new MultiMesh { TransformFormat=MultiMesh.TransformFormatEnum.Transform3D,Mesh=part.Mesh,InstanceCount=count };
            int index=0;
            var lo=new Vector3(float.PositiveInfinity,float.PositiveInfinity,float.PositiveInfinity);
            var hi=-lo;
            foreach(var stop in stops)
            {
                if(!part.Fits(stop))continue;
                var xf=part.Placement(stop);
                mm.SetInstanceTransform(index++,xf);
                lo=lo.Min(xf.Origin); hi=hi.Max(xf.Origin);
            }
            float range=part.OnDeck ? 50f+lo.DistanceTo(hi)*.5f : 180f;
            tile.AddChild(new MultiMeshInstance3D { Name=part.Name,Multimesh=mm,VisibilityRangeEnd=range,VisibilityRangeEndMargin=12f });
        }
    }
}
