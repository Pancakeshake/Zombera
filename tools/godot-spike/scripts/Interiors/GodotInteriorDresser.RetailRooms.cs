// Fit specialist shop equipment to the actual customer rooms and reserve the public side of each fixture.
using System;
using System.Collections.Generic;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    internal static class RetailFixtureCatalog
    {
        internal sealed record Fixture(string Kit,string Id,string[] Rooms,float[] Size,string Layout)
        {
            internal Vector3 Envelope => new(Size[0],Size[1],Size[2]);
        }
        internal static readonly Fixture[] All = Read();
        internal static readonly Dictionary<(string Kit,string Room),Fixture> ByRoom = IndexRooms();
        private static Fixture[] Read()
        {
            var text=FileAccess.GetFileAsString("res://assets/furniture_craft/retail-catalog.json");
            return JsonSerializer.Deserialize<Fixture[]>(text,new JsonSerializerOptions { PropertyNameCaseInsensitive=true });
        }

        private static Dictionary<(string,string),Fixture> IndexRooms()
        {
            Dictionary<(string,string),Fixture> result=new();
            foreach (var fixture in All)
                foreach (var room in fixture.Rooms) result.Add((fixture.Kit,room),fixture);
            return result;
        }
    }

    public sealed partial class GodotInteriorDresser
    {
        private string PlaceRetailRoom(CutawayRoomInfo room,Basis rotation,Vector3 origin,float maxX,float maxZ)
        {
            var id=_logicalRoomIds.GetValueOrDefault(room.RoomId,room.RoomId);
            if (!RetailFixtureCatalog.ByRoom.TryGetValue((_authoredKitId,id),out var fixture)) return null;
            bool At(float x,float z,float yaw) => TryEmitRealPropInRoom(fixture.Id,rotation,origin,x,0,z,yaw,fixture.Envelope,
                room.CenterX,room.CenterZ,room.Width,room.Depth,maxX,maxZ,exactPosition:true);
            int count=0;
            if (fixture.Layout is "booths" or "lanes" or "islands") count=FitRetailRows(room,fixture,At);
            if (count>0) return fixture.Id;
            bool placed=TryPlaceFixtureInRoom(fixture.Id,fixture.Envelope,0,0,room,rotation,origin,maxX,maxZ);
            if (!placed) return null;
            if (fixture.Layout=="shelves" && room.Width*room.Depth>29)
                TryPlaceFixtureInRoom(fixture.Id,fixture.Envelope,2,0,room,rotation,origin,maxX,maxZ);
            return fixture.Id;
        }

        // Booths leave an approach alongside their table; checkout belts keep parallel queue lanes.
        private static int FitRetailRows(CutawayRoomInfo room,RetailFixtureCatalog.Fixture fixture,Func<float,float,float,bool> place)
        {
            var size=fixture.Envelope;
            bool turn=room.Depth>room.Width;
            float span=turn ? room.Depth : room.Width;
            float cross=turn ? room.Width : room.Depth;
            float pitch=size.X+1.1f, depth=size.Z+1.05f;
            int columns=Math.Clamp((int)((span-.4f)/pitch),1,4);
            int rows=Math.Clamp((int)((cross-.45f)/depth),1,fixture.Layout=="booths" ? 3 : 2);
            int placed=0;
            for (int z=0; z<rows; z++)
            for (int x=0; x<columns; x++)
            {
                float along=(x-(columns-1)*.5f)*pitch, across=(z-(rows-1)*.5f)*depth;
                float yaw=turn ? 90f : 0f;
                if (place(room.CenterX+(turn?across:along),room.CenterZ+(turn?along:across),yaw)) placed++;
            }
            return placed;
        }
    }
}
