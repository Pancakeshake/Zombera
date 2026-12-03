// Selects resident services using authored room labels, including upper floor utility and store rooms.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        internal readonly record struct ServiceRoute(string RoomId,string Key,float DoorX,float DoorZ,float BendX,float BendZ,float UseX,float UseZ,float ClearWidth);
        internal List<ServiceRoute> ResidentRoutes { get; set; }

        internal static float ResidentServiceRadius(string key) => key switch
        {
            "home-pram-bay" or "home-tenant-lockers" or "home-concierge" => .36f,
            "home-yoga" => .40f, "home-drying-airer" => .30f,"home-luggage-rack" => .28f,
            "home-mop-sink" or "home-hot-water" or "home-potting" or "home-walk-in-robe" or "home-change-booth" or
                "home-scullery" or "home-game-table" => .34f,
            _ => 0f
        };

        private (bool Required,bool Reachable,BedroomRoute Route) ResidentRouteFor(HomeRoom fit,string key,Vector2 at,Vector2 pad,Vector2 face,Vector3 size)
        {
            if (ResidentServiceRadius(key) == 0) return (false,true,default);
            var footprint = face.X == 0 ? new Vector2(size.X,size.Z) : new Vector2(size.Z,size.X);
            var box = new Rect2(at-footprint*.5f,footprint);
            bool connected = TryBedroomPath(fit.Room,pad,box,out var path);
            return (true,connected,path);
        }

        private void ReserveResidentRoute(string room,string key,BedroomRoute path)
        {
            KeepBedroomPath(path);
            ResidentRoutes?.Add(new(room,key,path.Start.X,path.Start.Y,path.Bend.X,path.Bend.Y,path.End.X,path.End.Y,2*BedroomPathRadius));
        }

        private static (string Key, Vector3 Size, float Radius) ResidentService(string role,string label)
        {
            return role switch
            {
                "Storage" when label.Contains("pram") => ("home-pram-bay",new(.56f,1.0f,.85f),.36f),
                "Storage" when label.Contains("resident storage") || label.Contains("residents store") => ("home-tenant-lockers",new(1.26f,1.67f,.47f),.36f),
                "Utility" when label.Contains("cleaner") || label.Contains("maintenance") => ("home-mop-sink",new(1.02f,1.38f,.55f),.34f),
                "Utility" when label.Contains("plant") || label.EndsWith(" services") => ("home-hot-water",new(.75f,1.64f,.51f),.34f),
                "Storage" when label.Contains("garden and household") => ("home-potting",new(1.18f,1.16f,.54f),.34f),
                "Storage" when label.Contains("walk-in ward") || label.Contains("walk-in robe") => ("home-walk-in-robe",new(1.19f,1.70f,.404f),.34f),
                "ChangeRoom" => ("home-change-booth",new(.88f,1.75f,.61f),.34f),
                "Reception" => ("home-concierge",new(1.42f,1.52f,.55f),.36f),
                "Office" when label.Contains("concierge") || label.Contains("reception") => ("home-concierge",new(1.42f,1.52f,.55f),.36f),
                "Storage" when label.Contains("scullery") => ("home-scullery",new(1.16f,1.24f,.546f),.34f),
                _ => default
            };
        }

        private string FitResidentService(HomeRoom room,string role,string label)
        {
            var (key,size,radius) = ResidentService(role,label);
            if (key == null || !FitStation(room,key,size,radius,false,out var station)) return null;
            if (key == "home-concierge")
                RegisterServiceSocket(room,"Visitor",GodotInteriorSocketType.FrontCounter_Customer,
                    station.Offset(0,station.Size.Z*.5f+radius+.19f),-station.Front);
            return key;
        }

        private void FitSharedActivity(HomeRoom room,string role,string label)
        {
            if (role == "Gym" && label.Contains("yoga") &&
                FitStation(room,"home-yoga",new(.88f,.40f,1.69f),.40f,false,out var mat))
                RegisterServiceSocket(room,"Mat",GodotInteriorSocketType.Gym_Exercise,mat.Offset(.07f,.07f),-mat.Front);
            if (role != "Lounge" || !IsSharedLounge(label)) return;
            if (!FitStation(room,"home-game-table",new(1.36f,.85f,.66f),.34f,false,out var table)) return;
            float seatX = table.Size.X*(.523f/1.36f);
            RegisterServiceSocket(room,"SeatA",GodotInteriorSocketType.Waiting_Seated,table.Offset(-seatX,0),table.Right);
            RegisterServiceSocket(room,"SeatB",GodotInteriorSocketType.Waiting_Seated,table.Offset(seatX,0),-table.Right);
        }

        private static bool IsSharedLounge(string label) => label.Contains("social") || label.Contains("community") || label.Contains("shared lounge");

        private void RegisterServiceSocket(HomeRoom room,string suffix,GodotInteriorSocketType type,Vector2 at,Vector2 facing)
        {
            string id = $"service_{_authoredKitId}_{ActiveStoreyIndex}_{room.Room.RoomId}_{suffix}";
            var socket = _activeSockets.Find(s => s.SocketId == id);
            if (socket == null)
            {
                if (_activeSockets.Count >= MaxRenderedSockets) return;
                socket = new GodotResolvedNpcSocket { SocketId = id, BuildingId = _authoredKitId,
                    BuildingIndex = ActiveCutawayBuildingIndex, RoomId = room.Room.RoomId, FloorLevel=ActiveStoreyIndex,
                    SocketType = type, RawKind = type.ToString(), Sex = (ActiveCutawayBuildingIndex & 1) == 0 ? "female" : "male" };
                _activeSockets.Add(socket);
            }
            socket.WorldPosition = room.Origin + room.Rotation*new Vector3(at.X,GetPropFloorBaseY(),at.Y);
            socket.WorldForward = room.Rotation*new Vector3(facing.X,0,facing.Y);
            _fittedHomeSockets.Add(socket);
        }

        private void FitGuestLuggage(CutawayRoomInfo room,Basis rotation,Vector3 origin,float maxX,float maxZ)
        {
            if (!RoomNamed(room,"guest")) return;
            FitStation(new(room,rotation,origin,maxX,maxZ),"home-luggage-rack",new(.66f,.776f,.345f),.28f,false,out _);
        }
    }
}
