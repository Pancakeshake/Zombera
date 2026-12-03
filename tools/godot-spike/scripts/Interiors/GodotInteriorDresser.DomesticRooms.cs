// Fits domestic appliances and places tabletop items and chairs in the fitted furniture frame.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private readonly record struct HomeStation(Vector2 At, Vector2 Front, float Yaw, Vector3 Size)
        {
            public Vector2 Right => new(Front.Y, -Front.X);
            public Vector2 Offset(float x, float z) => At + Right * x + Front * z;
        }

        private readonly HashSet<GodotResolvedNpcSocket> _fittedHomeSockets = new();
        private readonly HashSet<string> _homeSeatedRooms = new(StringComparer.Ordinal);
        internal readonly record struct HomeFitSample(string RoomId, string Role, string Key, float X, float Z, float Y,
            float Facing, float Width, float Height, float Depth);
        internal List<HomeFitSample> HomeFitSamples { get; set; }

        private readonly record struct HomeRoom(CutawayRoomInfo Room, Basis Rotation, Vector3 Origin, float MaxX, float MaxZ);

        private string PlaceDomesticRoom(CutawayRoomInfo room, Basis rot, Vector3 origin, float maxX, float maxZ)
        {
            var fit = new HomeRoom(room, rot, origin, maxX, maxZ);
            var amenity = PlaceHomeAmenity(fit);
            if (amenity != null) return amenity;
            var primary = room.Role switch
            {
                "Kitchen" => FitHomeKitchen(fit),
                "Bathroom" => FitHomeBathroom(fit),
                "Utility" when RoomNamed(room, "laundry") => FitHomeLaundry(fit),
                "Dining" => FitHomeDining(fit),
                "LivingRoom" => FitMediaRoom(fit),
                "Office" => FitHomeStudy(fit),
                _ => null,
            };
            if (room.Role == "LivingRoom" && (RoomNamed(room,"social") || RoomNamed(room,"community") || RoomNamed(room,"shared lounge")))
                FitSharedActivity(fit,"Lounge","shared lounge");
            return primary;
        }

        private bool RoomNamed(CutawayRoomInfo room, string term)
        {
            string logical = _logicalRoomIds.GetValueOrDefault(room.RoomId, room.RoomId);
            if (logical.Contains(term, StringComparison.OrdinalIgnoreCase)) return true;
            foreach (var source in _selectedPlan.Rooms)
                if (source.Id == logical) return source.Label?.Contains(term, StringComparison.OrdinalIgnoreCase) == true;
            return false;
        }

        private string FitHomeKitchen(HomeRoom fit)
        {
            if (!FitStation(fit, "oven", new(.66f,.80f,.47f), .33f, false, out var oven)) return null;
            AttachHomeFinish(fit,oven,"home-hob",oven.Offset(0,.04f),.035f,
                new(oven.Size.X+.005f,oven.Size.Y+.049f,oven.Size.Z+.082f));
            FitStation(fit, "fridge", new(.73f,1.42f,.65f), .31f, false, out _);
            if (FitStation(fit, "kitchen_sink", new(.77f,1.01f,.54f), .27f, false, out var sink))
                AttachHomeFinish(fit,sink,"home-sink-cabinet",sink.At,0f,
                    new(sink.Size.X*.98f,sink.Size.Y*.72f,sink.Size.Z*.96f));
            FitCounter(fit, oven);
            return "oven";
        }

        private string FitHomeBathroom(HomeRoom fit)
        {
            bool wc = RoomNamed(fit.Room,"wc") || RoomNamed(fit.Room,"toilet") || RoomNamed(fit.Room,"powder");
            bool transfer = !wc && RoomNamed(fit.Room,"accessible") &&
                FitStation(fit,"home-transfer-shower",new(1.04f,2.01f,.85f),.46f,false,out _);
            bool toilet = FitStation(fit,"toilet",new(.36f,.77f,.59f),.19f,false,out _);
            bool shower = transfer || !wc && FitStation(fit,"home-shower",new(.90f,2.08f,.90f),.30f,false,out _);
            if (!toilet && !shower) return null;
            TryPlaceFixtureInRoom("washbasin",new(.58f,.30f,.44f),2,.52f,fit.Room,fit.Rotation,fit.Origin,fit.MaxX,fit.MaxZ);
            return toilet ? "toilet" : transfer ? "home-transfer-shower" : "home-shower";
        }

        private string FitHomeLaundry(HomeRoom fit)
        {
            if (!FitStation(fit,"home-washer",new(.646f,.96f,.686f),.31f,false,out var washer)) return null;
            // Small laundries use the free washer lid as their folding surface.
            FitCounter(fit, washer);
            FitStation(fit,"home-drying-airer",new(.84f,.84f,.51f),.30f,false,out _);
            return "home-washer";
        }

        private void FitCounter(HomeRoom fit, HomeStation appliance)
        {
            var size = new Vector3(.90f,.88f,.62f);
            foreach (float side in ChairSides)
            {
                var at = appliance.Offset(side * ((appliance.Size.X + size.X) * .5f + .18f), (size.Z - appliance.Size.Z) * .5f);
                var pad = at + appliance.Front * (size.Z * .5f + .42f);
                if (!FreeHomeApproach(fit.Room,pad,.26f,false) || !EmitHome(fit,"home-worktop",at,0f,appliance.Yaw,size)) continue;
                _walkwayCorridors.Add((pad.X,pad.Y,pad.X,pad.Y,.26f));
                return;
            }
            FitStation(fit,"home-worktop",size,.26f,false,out _);
        }

        private string FitHomeDining(HomeRoom fit)
        {
            if (!FitStation(fit,"dining_table",new(1.45f,.78f,.85f),.31f,true,out var table)) return null;
            bool two = table.Size.X > 1.1f;
            float offset = two ? table.Size.X * .24f : 0f;
            bool near = SeatAt(fit,table,"dining_chair",offset,1);
            if (two) near |= SeatAt(fit,table,"dining_chair",-offset,1);
            if (!near && two) SeatAt(fit,table,"dining_chair",0,1);
            bool opposite = SeatAt(fit,table,"dining_chair",offset,-1);
            if (opposite && two) SeatAt(fit,table,"dining_chair",-offset,-1);
            OnStation(fit,table,"dining_bread",new(.31f,.075f,.19f),0,0);
            return "dining_table";
        }

        private string FitHomeStudy(HomeRoom fit)
        {
            if (!FitStation(fit,"office_desk",new(1.55f,.76f,.73f),.35f,true,out var desk)) return null;
            SeatAt(fit,desk,"office_chair",0,1);
            OnStation(fit,desk,"monitor",new(.50f,.41f,.24f),0,-desk.Size.Z*.21f);
            OnStation(fit,desk,"keyboard_mouse",new(.46f,.032f,.20f),0,desk.Size.Z*.21f);
            return "office_desk";
        }

        private bool SeatAt(HomeRoom fit, HomeStation parent, string key, float x, int side)
        {
            var size = key == "dining_chair" ? new Vector3(.39f,.86f,.45f) : new Vector3(.58f,.90f,.54f);
            var at = parent.Offset(x, side*(parent.Size.Z*.5f + size.Z*.5f + .18f));
            var yaw = parent.Yaw + (side > 0 ? 180f : 0f);
            if (!EmitHome(fit,key,at,0f,yaw,size)) return false;
            BindHomeSeat(fit, key, at, -side * parent.Front);
            if (key == "dining_chair")
                OnStation(fit,parent,"dining_plate",new(.22f,.08f,.22f),x,side*parent.Size.Z*.27f);
            return true;
        }

        private void AttachHomeFinish(HomeRoom fit,HomeStation anchor,string key,Vector2 at,float baseY,Vector3 size)
        {
            if (IsLocalPointInVisibleRoom(at.X,at.Y))
            {
                var origin = fit.Origin + fit.Rotation * new Vector3(at.X,GetPropFloorBaseY()+baseY,at.Y);
                var basis = fit.Rotation * Basis.FromEuler(new(0,Mathf.DegToRad(anchor.Yaw),0));
                if (!_propLibrary.TryEnqueueProp(key,origin,basis,size)) return;
            }
            HomeFitSamples?.Add(new(fit.Room.RoomId,fit.Room.Role,key,at.X,at.Y,baseY,anchor.Yaw,size.X,size.Y,size.Z));
        }

        private void OnStation(HomeRoom fit, HomeStation parent, string key, Vector3 size, float x, float z) =>
            EmitHome(fit,key,parent.Offset(x,z),parent.Size.Y+.003f,parent.Yaw,size);

        private bool FitStation(HomeRoom fit, string key, Vector3 request, float frontRadius, bool chair, out HomeStation station)
        {
            station = default;
            var def = _loader?.TryGetPropDef(key);
            var target = def == null ? request : request.Min(def.EffectiveSize);
            var size = _propLibrary.FittedSize(def?.PropId ?? key,target);
            foreach (float yaw in FixtureAngles)
            {
                var front = new Vector2(Mathf.Sin(Mathf.DegToRad(yaw)),Mathf.Cos(Mathf.DegToRad(yaw))).Round();
                var dim = front.X == 0 ? new Vector2(size.X,size.Z) : new Vector2(size.Z,size.X);
                float inset = key is "home-upright-piano" or "home-linen" or "home-play-shelf" ? .145f : .24f;
                var half = dim*.5f + Vector2.One*inset;
                var lo = new Vector2(fit.Room.MinX,fit.Room.MinZ)+half;
                var hi = new Vector2(fit.Room.MaxX,fit.Room.MaxZ)-half;
                if (lo.X > hi.X || lo.Y > hi.Y) continue;
                if (FitStationAlongWall(fit,key,request,size,front,yaw,lo,hi,frontRadius,chair,out station)) return true;
            }
            return false;
        }

        private static readonly float[] HomeWallFractions = { .5f, .15f, .85f, 0f, 1f };

        private bool FitStationAlongWall(HomeRoom fit,string key,Vector3 request,Vector3 size,Vector2 face,
            float yaw,Vector2 lo,Vector2 hi,float radius,bool chair,out HomeStation station)
        {
            station = default;
            foreach (float f in HomeWallFractions)
            {
                Vector2 at = lo.Lerp(hi,f);
                if (face.X != 0) at.X = face.X > 0 ? lo.X : hi.X;
                else at.Y = face.Y > 0 ? lo.Y : hi.Y;
                var pad = at + face*(size.Z*.5f+radius+.19f);
                if (!FreeHomeApproach(fit.Room,pad,radius,chair)) continue;
                var access = ResidentRouteFor(fit,key,at,pad,face,size);
                if (!access.Reachable || !EmitHome(fit,key,at,0f,yaw,request)) continue;
                if (access.Required) ReserveResidentRoute(fit.Room.RoomId,key,access.Route);
                if (!chair) _walkwayCorridors.Add((pad.X,pad.Y,pad.X,pad.Y,radius));
                station = new(at,face,yaw,size);
                return true;
            }
            return false;
        }

        private bool FreeHomeApproach(CutawayRoomInfo room,Vector2 pad,float radius,bool chair)
        {
            if (pad.X-radius < room.MinX || pad.X+radius > room.MaxX || pad.Y-radius < room.MinZ || pad.Y+radius > room.MaxZ)
                return false;
            if (_kitFloorTris.Count > 0 && !IsFootprintInsideKitFloor(pad.X,pad.Y,radius,radius)) return false;
            if (OverlapsAnyOccupied(pad.X,pad.Y,radius,radius,0)) return false;
            return !chair || !ViolatesDoorOrWalkway(pad.X,pad.Y,radius,radius);
        }

        private void BindHomeSeat(HomeRoom fit, string key, Vector2 at, Vector2 direction)
        {
            if (_homeSeatedRooms.Contains(fit.Room.RoomId)) return;
            var type = key switch { "dining_chair" => GodotInteriorSocketType.Sit_Eat, "office_chair" => GodotInteriorSocketType.Sit_DeskWork, _ => GodotInteriorSocketType.Sit_WatchTV };
            var socket = _activeSockets.Find(s => s.RoomId == fit.Room.RoomId && s.FloorLevel == ActiveStoreyIndex && s.SocketType == type);
            if (socket == null)
            {
                if (_activeSockets.Count >= MaxRenderedSockets) return;
                socket = new GodotResolvedNpcSocket {
                    SocketId = $"domestic_{_authoredKitId}_{ActiveStoreyIndex}_{fit.Room.RoomId}_{type}",
                    BuildingIndex = ActiveCutawayBuildingIndex, BuildingId = _authoredKitId, RoomId = fit.Room.RoomId,
                    FloorLevel = ActiveStoreyIndex, SocketType = type, RawKind = type.ToString(), Sex = (ActiveCutawayBuildingIndex & 1) == 0 ? "female" : "male"
                };
                _activeSockets.Add(socket);
            }
            _homeSeatedRooms.Add(fit.Room.RoomId);
            _fittedHomeSockets.Add(socket);
            socket.WorldPosition = fit.Origin + fit.Rotation * new Vector3(at.X,GetPropFloorBaseY(),at.Y);
            socket.WorldForward = fit.Rotation * new Vector3(direction.X,0f,direction.Y);
        }

        private bool EmitHome(HomeRoom fit, string key, Vector2 at, float baseY, float yaw, Vector3 size)
        {
            if (!TryEmitRealPropInRoom(key,fit.Rotation,fit.Origin,at.X,baseY,at.Y,yaw,size,fit.Room.CenterX,fit.Room.CenterZ,
                fit.Room.Width,fit.Room.Depth,fit.MaxX,fit.MaxZ,exactPosition:true)) return false;
            if (HomeFitSamples != null)
            {
                var def = _loader.TryGetPropDef(key);
                var bounds = _propLibrary.FittedSize(def?.PropId ?? key, def == null ? size : size.Min(def.EffectiveSize));
                HomeFitSamples.Add(new(fit.Room.RoomId,fit.Room.Role,key,at.X,at.Y,baseY,yaw,bounds.X,bounds.Y,bounds.Z));
            }
            return true;
        }
    }
}
