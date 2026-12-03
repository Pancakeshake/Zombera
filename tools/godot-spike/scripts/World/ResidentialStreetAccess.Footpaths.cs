// Connects an actual front landing to its sidewalk and reserves the route through fences and yard planting.
using System;
using System.Collections.Generic;
using Godot;
using Zombera.World.Roads;

namespace Zombera.GodotSpike;

internal sealed partial class ResidentialStreetAccess
{
    private readonly Action<int,Vector2,List<BuildingEntryAccess>> _alternateEntries;
    private readonly List<BuildingEntryAccess> _alternateDoors=new();
    internal int AlternateDoorWalks { get; private set; }

    private void PlanPedestrian(int id,float[] parcel,RoadPolyline road,Vector2 street)
    {
        var preferred=_entryAt?.Invoke(id,street);
        if(preferred!=null && TryPedestrianEntry(id,parcel,road,preferred))return;
        if(_alternateEntries==null)return;
        _alternateDoors.Clear();
        _alternateEntries(id,street,_alternateDoors);
        foreach(var door in _alternateDoors)
        {
            if(ReferenceEquals(door,preferred)||!TryPedestrianEntry(id,parcel,road,door))continue;
            AlternateDoorWalks++;
            return;
        }
    }

    private bool TryPedestrianEntry(int id,float[] parcel,RoadPolyline road,BuildingEntryAccess entry)
    {
        var tip=entry.RunStart+entry.RunOut*(entry.Run+entry.Toe);
        var start=new Vector2(tip.X,tip.Z);
        if(!Inside(parcel,start))return false;
        var axis=Project(start,road);
        var outward=(start-axis).Normalized();
        var mouth=axis+outward*MathF.Max(2.4f,road.widthMeters*.5f);
        float length=start.DistanceTo(mouth);
        if(length<2.0f||length>34f||start.DistanceTo(axis)<length)return false;
        var run=new Run(id,road.id,start,mouth,outward,.64f,false);
        if(!ClearWalk(run,parcel)||CrossesAnotherRoad(run,road))return false;
        Add(run);
        DoorHeights[id]=entry.FootCenter;
        return true;
    }

    private bool ClearWalk(Run run,float[] parcel)
    {
        var end=run.Mouth+run.Out*1.48f;
        float length=run.Start.DistanceTo(end);
        int n=Math.Max(1,(int)MathF.Ceiling(length));
        var cross=run.Across*run.HalfWidth;
        float prev=Ground(run.Start);
        for(int i=0;i<=n;i++)
        {
            var p=run.Start.Lerp(end,(float)i/n);
            if(p.DistanceTo(end)>3.0f&&(!Inside(parcel,p-cross)||!Inside(parcel,p+cross)))return false;
            var own=p.DistanceTo(run.Start)<1.4f?_scene.Buildings[run.Building]:null;
            if(Blocked(p,own)||Blocked(p-cross,own)||Blocked(p+cross,own))return false;
            float y=Ground(p);
            if(MathF.Abs(y-prev)>.22f*length/n || MathF.Abs(Ground(p+cross)-Ground(p-cross))>.12f)return false;
            prev=y;
        }
        return true;
    }

}
