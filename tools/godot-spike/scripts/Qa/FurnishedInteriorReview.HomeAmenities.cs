// Verifies residential access pads and sightlines on the same fitted catalog rooms the player uses.
using Godot;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

namespace Zombera.GodotSpike
{
    public partial class FurnishedInteriorReview
    {
        private static readonly (string Key,string File)[] AmenityViews = {
            ("home-boot-bench","13-boot"),("home-mailboxes","14-mail"),("home-cycle-rack","15-cycle"),
            ("home-recycling","16-recycling"),("home-pantry","17-pantry"),("home-linen","18-linen"),
            ("home-repair-bench","19-workbench"),("home-easel","20-art"),("home-upright-piano","21-music"),
            ("home-treadmill","22-gym"),("home-transfer-shower","23-transfer"),("home-play-shelf","24-child"),
            ("tv_oled","25-media")
        };

        private async Task CaptureAmenities(GodotInteriorDresser dresser,string output)
        {
            var camera = GetNode<Camera3D>("Camera3D");
            foreach (var (key,file) in AmenityViews)
            {
                string preferred = key switch { "home-mailboxes" => "l0_parcels","home-boot-bench" => "l0_boot_room",_ => "" };
                var item = dresser.HomeFitSamples.FirstOrDefault(s => s.Key == key && s.RoomId == preferred);
                if (item.Key == null) item = dresser.HomeFitSamples.FirstOrDefault(s => s.Key == key);
                if (item.Key == null) continue;
                dresser.FrameHomeAmenity(camera,item);
                await CaptureShopView(output,file);
                if (key == "tv_oled")
                {
                    dresser.FrameMediaRoom(camera,item);
                    await CaptureShopView(output,"25-media-room");
                }
            }
        }
    }

    public sealed partial class GodotInteriorDresser
    {
        internal void CheckHomeAmenities(string output,string suffix)
        {
            var result = HomeFitSamples.Where(s => HomeAccessRadius(s.Key) > 0).Select(s => {
                float radius = HomeAccessRadius(s.Key);
                var face = Vector2.Down.Rotated(-Mathf.DegToRad(s.Facing));
                var pad = new Vector2(s.X,s.Z)+face*(s.Depth*.5f+radius+.19f);
                if (OverlapsAnyOccupied(pad.X,pad.Y,radius,radius,0))
                    throw new InvalidDataException($"{_authoredKitId}/{s.RoomId} blocked {s.Key} approach.");
                return new { s.Key,s.RoomId,approachX=pad.X,approachZ=pad.Y,clearDiameterM=2*radius };
            }).ToArray();
            foreach (var screen in HomeFitSamples.Where(s => s.Key=="tv_oled"))
            {
                var seat = HomeFitSamples.First(s => s.RoomId==screen.RoomId && s.Key is "sofa_2seat" or "sofa_3seat");
                var facing = Vector2.Down.Rotated(-Mathf.DegToRad(seat.Facing));
                var toScreen = new Vector2(screen.X-seat.X,screen.Z-seat.Z);
                if (toScreen.Dot(facing) < 1.59f || toScreen.Normalized().Dot(facing) < .95f)
                    throw new InvalidDataException($"{seat.RoomId} media seat faces away from screen.");
            }
            File.WriteAllText(Path.Combine(output,$"amenity-access{suffix}.json"),JsonSerializer.Serialize(result));
        }

        private static float HomeAccessRadius(string key) => key switch {
            "home-mailboxes" or "home-cycle-rack" or "home-repair-bench" => .36f,
            "home-boot-bench" or "home-upright-piano" => .32f, "home-recycling" => .38f,
            "home-pantry" => .31f, "home-linen" => .30f,"home-easel" => .35f,"home-treadmill" => .48f,
            "home-transfer-shower" => .46f,"home-play-shelf" => .25f,_ => 0f
        };

        internal void FrameMediaRoom(Camera3D camera,HomeFitSample screen)
        {
            var seat = HomeFitSamples.First(s => s.RoomId==screen.RoomId && s.Key is "sofa_3seat" or "sofa_2seat");
            var frame = Basis.FromEuler(new Vector3(0,_activeYawRad,0));
            var center = _activeGroundOrigin + frame * new Vector3((seat.X+screen.X)*.5f,GetPropFloorBaseY()+.57f,(seat.Z+screen.Z)*.5f);
            var toScreen = frame * new Vector3(screen.X-seat.X,0,screen.Z-seat.Z);
            var side = toScreen.Normalized().Cross(Vector3.Up);
            float range = Mathf.Clamp(toScreen.Length()*.92f+1.0f,3.0f,7.0f);
            var direction = (side + Vector3.Up*2.65f-toScreen.Normalized()*.08f).Normalized();
            camera.Size = range;
            camera.Position = center+direction*6.5f;
            camera.Near = 3.65f;
            camera.LookAt(center);
        }

        internal void FrameHomeAmenity(Camera3D camera,HomeFitSample item)
        {
            var frame = Basis.FromEuler(new Vector3(0,_activeYawRad,0));
            var axes = frame * Basis.FromEuler(new Vector3(0,Mathf.DegToRad(item.Facing),0));
            var center = _activeGroundOrigin + frame * new Vector3(item.X,GetPropFloorBaseY()+item.Y+item.Height*.50f,item.Z);
            var dir = (axes.Z+axes.X*.25f+Vector3.Up*.40f).Normalized();
            camera.Size = Math.Max(1.0f,Math.Max(item.Width*.98f,Math.Max(item.Height*1.34f,item.Depth*1.26f)));
            camera.Position = center + dir*3.1f;
            camera.Near = 1.78f;
            camera.LookAt(center);
        }
    }
}
