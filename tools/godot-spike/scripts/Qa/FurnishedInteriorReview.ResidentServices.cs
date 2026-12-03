// Records real room-to-furniture access routes and checks attached service sockets in transformed catalog kits.
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;

namespace Zombera.GodotSpike
{
    public partial class FurnishedInteriorReview
    {
        private static readonly (string Key,string File)[] ResidentViews = {
            ("home-pram-bay","13-pram"),("home-tenant-lockers","14-lockers"),("home-mop-sink","15-janitor"),
            ("home-hot-water","16-plant"),("home-potting","17-potting"),("home-walk-in-robe","18-dressing"),
            ("home-yoga","19-yoga"),("home-change-booth","20-changing"),("home-concierge","21-concierge"),
            ("home-scullery","22-scullery"),("home-game-table","23-games"),("home-drying-airer","24-airer"),("home-luggage-rack","25-luggage")
        };

        private async Task CaptureResidentServices(GodotInteriorDresser dresser,string output)
        {
            var camera=GetNode<Camera3D>("Camera3D");
            foreach (var (key,file) in ResidentViews)
            {
                var item=dresser.HomeFitSamples.FirstOrDefault(s=>s.Key==key);
                if (item.Key==null) continue;
                dresser.FrameHomeAmenity(camera,item);
                await CaptureShopView(output,file);
            }
        }
    }

    public sealed partial class GodotInteriorDresser
    {
        internal Vector2 ReviewOccupiedFloorProbe()
        {
            var rotation=Basis.FromEuler(new Vector3(0,_activeYawRad,0));
            foreach (var room in _activeRooms)
            {
                var world=_activeGroundOrigin+rotation*new Vector3(room.CenterX,0,room.CenterZ);
                if (TryGetActiveInteriorFloorY(world.X,world.Z,out _)) return new(world.X,world.Z);
            }
            throw new InvalidDataException("Ground storey has no walkable room sample.");
        }

        internal void CheckResidentRoutes(string output,string suffix)
        {
            if (ResidentRoutes==null) return;
            var rotation=Basis.FromEuler(new Vector3(0,_activeYawRad,0));
            var items=HomeFitSamples.Where(s=>ResidentServiceRadius(s.Key)>0).ToArray();
            if (ResidentRoutes.Count!=items.Length) throw new InvalidDataException("Missing fitted service route");
            var records=items.Select(s=>{
                var route=ResidentRoutes.Single(r=>r.RoomId==s.RoomId && r.Key==s.Key);
                var face=Vector2.Down.Rotated(-Mathf.DegToRad(s.Facing));
                var right=new Vector2(face.Y,-face.X);
                float radius=ResidentServiceRadius(s.Key);
                var at=new Vector2(s.X,s.Z);
                var use=at+face*(s.Depth*.5f+radius+.19f);
                if (use.DistanceTo(new(route.UseX,route.UseZ))>.012f || OverlapsAnyOccupied(use.X,use.Y,radius,radius,0))
                    throw new InvalidDataException($"{s.RoomId}: obstructed {s.Key} use area");
                if (!IsPointInKitFloor(use.X,use.Y)) throw new InvalidDataException("Service use area lost floor");
                int sockets=0;
                float error=0f;
                void Verify(string suffix,Vector2 pos,Vector2 heading,GodotInteriorSocketType type)
                {
                    var socket=_activeSockets.Single(a=>a.SocketId==$"service_{_authoredKitId}_{ActiveStoreyIndex}_{s.RoomId}_{suffix}");
                    var expected=_activeGroundOrigin+rotation*new Vector3(pos.X,GetPropFloorBaseY(),pos.Y);
                    float dist=socket.WorldPosition.DistanceTo(expected);
                    if (socket.SocketType!=type || dist>.01f || socket.WorldForward.Dot(rotation*new Vector3(heading.X,0,heading.Y))<.99f)
                        throw new InvalidDataException($"Incorrect {suffix} socket on {s.Key}");
                    sockets++; error=MathF.Max(error,dist);
                }
                if(s.Key=="home-yoga") Verify("Mat",at+.07f*right+.07f*face,-face,GodotInteriorSocketType.Gym_Exercise);
                if(s.Key=="home-concierge") Verify("Visitor",use,-face,GodotInteriorSocketType.FrontCounter_Customer);
                if(s.Key=="home-game-table")
                {
                    var offset=right*s.Width*(.523f/1.36f);
                    Verify("SeatA",at-offset,right,GodotInteriorSocketType.Waiting_Seated);
                    Verify("SeatB",at+offset,-right,GodotInteriorSocketType.Waiting_Seated);
                }
                return new { s.Key,s.RoomId,route,useAreaDiameterM=radius*2,sockets,maxSocketErrorM=error };
            }).ToArray();
            File.WriteAllText(Path.Combine(output,$"resident-services{suffix}.json"),JsonSerializer.Serialize(records));
        }
    }
}
