// Reserve accepted curb frontages before the street cells stream, and batch their boarding pads locally.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike;

public sealed partial class GodotStreetscapeDresser
{
    private BoxMesh _transitPad;
    private TransitStreetFurniture _stopFurniture;
    private readonly GodotWorldSceneData _transitWorldData;

    private void PrepareTransit()
    {
        if (_yardHeight == null) return;
        var data = _transitWorldData;
        var at=Time.GetTicksMsec();
        var sites = new CurbsideTransit(data,_scene,_yardHeight,TransitBlocked);
        data.BindTransit(sites.Plan());
        foreach(var stop in data.TransitFrontages)
        {
            var cell=CellAt(stop.Curb.X,stop.Curb.Y);
            (cell.Transit ??= new()).Add(stop);
        }
        GD.Print($"[Transit] authored={data.TransitSites.Count} plannedDirections={data.TransitStops.Count} planMs={Time.GetTicksMsec()-at}");
    }

    private bool TransitBlocked(Vector2 point,float depth)
    {
        if (depth>2f && _fields.RoadEdgeDist(point.X,point.Y)<0.85f) return true;
        if (_fields.InsideScaledBuilding(point.X,point.Y,0.9f) || InDriveway(point.X,point.Y)) return true;
        bool blocked=false;
        CheckResidentialTransitAccess(point,ref blocked);
        return blocked;
    }

    partial void CheckResidentialTransitAccess(Vector2 point,ref bool blocked);

    private void BuildTransit(Node3D node,List<CurbsideTransit.Stop> stops)
    {
        stops=stops.FindAll(stop=>stop.FittedDeck.HasValue);
        if(stops.Count==0)return;
        _transitPad ??= new BoxMesh { Size=new Vector3(2f*CurbsideTransit.HalfLength,1f,CurbsideTransit.Depth),
            Material=GD.Load<Material>("res://assets/shared_surface_library/Ground/sidewalk_concrete/sidewalk_concrete.tres") };
        var pads=new MultiMesh { TransformFormat=MultiMesh.TransformFormatEnum.Transform3D,
            Mesh=_transitPad,InstanceCount=stops.Count };
        for(int i=0;i<stops.Count;i++)
        {
            var s=stops[i];
            var along=new Vector3(s.Forward.X,s.Deck.Y,s.Forward.Y);
            var across=new Vector3(s.Outward.X,s.Deck.Z,s.Outward.Y);
            var pos=s.Point(0,CurbsideTransit.Depth/2);
            float thick=s.FoundationDepth();
            var basis=new Basis(along,Vector3.Up*thick,across);
            pads.SetInstanceTransform(i,new Transform3D(basis,new Vector3(pos.X,s.Height(0,CurbsideTransit.Depth/2)-thick/2,pos.Y)));
        }
        node.AddChild(new MultiMeshInstance3D { Name="BusBoardingPads", Multimesh=pads, VisibilityRangeEnd=260f });
        _stopFurniture ??= new TransitStreetFurniture((_root.GetParent() as ZomberaMain)?.AssetPaths);
        _stopFurniture.Build(node,stops);
    }

    internal void FitTransitDecks(Vector2 focus,float radius,Vector3[] vertices,Vector3[] normals)
    {
        var changed=TransitPadFitter.Fit(_transitWorldData.TransitStops,focus,radius,vertices,normals);
        var cells=new HashSet<Vector2I>();
        foreach(var stop in changed)cells.Add((Vector2I)(stop.Curb/CellM).Floor());
        foreach (var key in cells)
        {
            var tile = _streamer?.Get(key.X,key.Y);
            if (tile==null)continue;
            foreach (var child in tile.GetChildren())
            {
                string name=child.Name;
                if (name=="BusBoardingPads" || name.StartsWith("BusStop",StringComparison.Ordinal)) child.Free();
            }
            var record=_cells[((long)key.X<<32)|(uint)key.Y];
            BuildTransit(tile,record.Transit);
        }
    }
}
