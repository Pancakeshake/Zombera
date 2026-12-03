// Sample furnished cutaways on actual seed lots after walking the upstairs route.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Godot;

namespace Zombera.GodotSpike
{
    public partial class BuildingStairCityReview
    {
        private sealed record CityKitCheck(string Kit,int Building,string Use,int Rooms,int Floor,int Overlaps,int DoorConflicts,
            Dictionary<string,string> Fixtures);

        private static List<CityKitCheck> CheckCityInteriors(ZomberaMain main,GodotKitBuildingStreamer kits)
        {
            var selected=new Dictionary<string,(float Distance,int Index)>(StringComparer.Ordinal);
            string[] requested={"gas-station","supermarket","newsagent","high-school","bank","house-artist","bakery","butcher",
                "pub","restaurant","clothing-shop","drive-through-food","motel","hotel","dental-clinic","apartment-l-block"};
            foreach (var id in requested) selected[id]=(float.PositiveInfinity,-1);
            for (int i=0; i<main.WorldScene.Buildings.Count; i++)
            {
                if (!kits.TryGetKitPlan(i,out _,out var kit,out _) || !selected.TryGetValue(kit,out var prior)) continue;
                var lot=main.WorldScene.Buildings[i];
                float d=new Vector2(lot.X,lot.Z).DistanceSquaredTo(main.CityCenter);
                if (d<prior.Distance) selected[kit]=(d,i);
            }
            var results=new List<CityKitCheck>();
            foreach (var id in requested)
            {
                int i=selected[id].Index;
                if (i>=0) results.Add(InspectOccupiedLot(main,kits,i,id));
            }
            if (results.Count==0) throw new InvalidDataException("The loaded city contains none of the requested building kits.");
            return results;
        }

        private static CityKitCheck InspectOccupiedLot(ZomberaMain main,GodotKitBuildingStreamer kits,int index,string kit)
        {
            var world=main.Subsystems.WorldBuilder;
            var dresser=(GodotInteriorDresser)main.Subsystems.InteriorSystem;
            var lot=main.WorldScene.Buildings[index];
            world.UpdateStreaming(new(lot.X,lot.Z),0);
            if (!kits.TryGetArchitecture(index,out _,out var xf,out _)) throw new InvalidDataException(kit+" missing architecture");
            main.EnterableBuildings.RefreshProximity(xf.Origin);
            world.SetBuildingRoofCutaway(index,0);
            dresser.SyncExternalCutawayNow(index,0);
            for (int door=0; door<dresser.ActiveInteriorDoorCount; door++) dresser.SetInteriorDoorOpen(door,true);
            var audit=dresser.AuditActiveFurniture();
            if (dresser.AuthoredKitId!=kit || dresser.ActiveStoreyIndex!=0) throw new InvalidDataException(kit+" cutaway failed");
            return new(kit,index,lot.Use,dresser.ActiveRoomCount,dresser.ActiveStoreyIndex,audit.Overlaps,audit.DoorClips,
                new Dictionary<string,string>(dresser.EssentialRoomFixtures));
        }
    }
}
