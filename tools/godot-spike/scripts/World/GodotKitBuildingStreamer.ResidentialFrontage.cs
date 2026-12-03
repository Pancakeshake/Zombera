// Uses the same fitted stair or landing toe as the building's walkable entrance geometry.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike;

public sealed partial class GodotKitBuildingStreamer
{
    private BuildingEntryAccess FitOpeningProfile(int record,Transform3D xf,Vector3 local,Vector3 normal,float width,bool vehicle,int doorCount)
    {
        var threshold=xf*local;
        var heading=(xf.Basis*normal).Normalized();
        float worldWidth=width*(xf.Basis*Vector3.Up.Cross(normal)).Length();
        var entry=FitBestEntry(record,threshold,heading,worldWidth,vehicle);
        return doorCount>1&&!RouteIsClear(record,entry)?null:entry;
    }

    // Bake each actually streamed opening once. Street reservations and streamed meshes use the same fitted plan.
    private readonly Dictionary<int,List<(BuildingEntryAccess Plan,int Doors)>> _streetEntryProfiles=new();
    private List<(BuildingEntryAccess Plan,int Doors)> _fittingStreetEntries;

    internal void PrepareStreetEntrances(ResidentialStreetAccess access)
    {
        var visibleEntries=_entryCells;
        _entryCells=new();
        try
        {
            for(int building=0;building<_scene.Buildings.Count;building++)
            {
                int record=FindRecordCached(_scene,building);
                if(record<0||_suppressed[record]||_assign[record].Kit<0||_streetEntryProfiles.ContainsKey(record))continue;
                FitEntryFoundation(record);
                _fittingStreetEntries=new();
                FitEntries(record);
                _streetEntryProfiles.Add(record,_fittingStreetEntries);
                foreach(var item in _fittingStreetEntries)access.ReserveExistingEntry(building,item.Plan);
            }
        }
        finally
        {
            _fittingStreetEntries=null;
            _entryCells=visibleEntries;
        }
        // The initial focus was streamed before city-wide profiles existed. Apply its final mesh and heights immediately.
        if(visibleEntries.Count!=0)WriteEntryAccess();
    }

    internal void AlternateFootpathEntries(int building,Vector2 frontage,List<BuildingEntryAccess> doors)
    {
        int record=FindRecordCached(_scene,building);
        if(!_streetEntryProfiles.TryGetValue(record,out var entries))return;
        foreach(var item in entries)
        {
            var entry=item.Plan;
            if(entry.Vehicle)continue;
            var toe=entry.RunStart+entry.RunOut*(entry.Run+entry.Toe);
            var direction=frontage-new Vector2(toe.X,toe.Z);
            // A side door is viable if a walker can leave its last tread without doubling back through the stairs.
            if(direction.Dot(new Vector2(entry.RunOut.X,entry.RunOut.Z))<-0.05f)continue;
            doors.Add(entry);
        }
        doors.Sort((a,b)=>ToeDistance(a,frontage).CompareTo(ToeDistance(b,frontage)));
    }

    private static float ToeDistance(BuildingEntryAccess entry,Vector2 frontage)
    {
        var toe=entry.RunStart+entry.RunOut*(entry.Run+entry.Toe);
        return frontage.DistanceSquaredTo(new(toe.X,toe.Z));
    }

    internal BuildingEntryAccess FrontFootpathEntry(int building,Vector2 frontage)
    {
        int record=FindRecordCached(_scene,building);
        if(!_streetEntryProfiles.TryGetValue(record,out var entries))return null;
        BuildingEntryAccess best=null;
        float nearest=float.PositiveInfinity;
        foreach(var item in entries)
        {
            var entry=item.Plan;
            if(entry.Vehicle)continue;
            var toRoad=frontage-new Vector2(entry.Threshold.X,entry.Threshold.Z);
            if(toRoad.Dot(new Vector2(entry.Out.X,entry.Out.Z))<0f)continue;
            var toe=entry.RunStart+entry.RunOut*(entry.Run+entry.Toe);
            float distance=frontage.DistanceSquaredTo(new(toe.X,toe.Z));
            if(distance>=nearest)continue;
            best=entry;nearest=distance;
        }
        return best;
    }
}
