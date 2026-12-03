// Checks furnishing-relative placements and frames the actual dresser geometry in residential rooms.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Godot;
using HomeSample = Zombera.GodotSpike.GodotInteriorDresser.HomeFitSample;

namespace Zombera.GodotSpike
{
    public partial class FurnishedInteriorReview
    {
        private static void ReviewHome(GodotInteriorDresser dresser, string output, string suffix = "")
        {
            var fits = dresser.HomeFitSamples;
            if (fits == null) return;
            string required = (dresser.AuthoredKitId,dresser.ActiveStoreyIndex) switch {
                ("house-2",0) => "dining_plate", ("house-ranch",0) => "home-shower",
                ("house-cottage",0) => "home-washer", ("house-farmhouse" or "house-home-office",0) => "keyboard_mouse",
                ("apartment-stepped",2) => "home-hob", _ => null };
            if (required != null && !fits.Any(x => x.Key == required))
                throw new InvalidDataException($"{dresser.AuthoredKitId}: expected fitted {required}");
            foreach (var item in fits)
            {
                string support = item.Key switch
                {
                    "dining_plate" or "dining_bread" => "dining_table",
                    "keyboard_mouse" or "monitor" => "office_desk",
                    "tv_oled" => "media_console",
                    _ => null,
                };
                if (item.Key == "home-hob" && !fits.Any(o => o.Key == "oven" && o.RoomId == item.RoomId &&
                    MathF.Abs(item.Y+item.Height-o.Height-.084f) < .012f)) throw new InvalidDataException("Cooktop missed oven");
                if (support != null && !fits.Any(table => table.RoomId == item.RoomId && table.Key == support && OnSupport(item,table)))
                    throw new InvalidDataException($"{dresser.AuthoredKitId}: {item.RoomId} {item.Key} missed its support");
                if (item.Key == "home-shower" && item.RoomId.Contains("_wc")) throw new InvalidDataException("Shower in separate WC");
            }
            dresser.CheckHomeAmenities(output,suffix);
            dresser.CheckResidentRoutes(output,suffix);
            File.WriteAllText(Path.Combine(output,$"domestic-fittings{suffix}.json"), JsonSerializer.Serialize(fits));
            File.WriteAllText(Path.Combine(output,$"domestic-seats{suffix}.json"), JsonSerializer.Serialize(dresser.CheckHomeSeats()));
        }

        private static bool OnSupport(HomeSample item,HomeSample parent)
        {
            var delta = new Vector2(item.X-parent.X,item.Z-parent.Z).Rotated(Mathf.DegToRad(parent.Facing));
            return MathF.Abs(item.Y-parent.Y-parent.Height) < .012f && MathF.Abs(delta.X) <= parent.Width*.5f &&
                MathF.Abs(delta.Y) <= parent.Depth*.5f;
        }

        private async Task CaptureHome(GodotInteriorDresser dresser, ReviewWorld world, string output)
        {
            var camera = GetNode<Camera3D>("Camera3D");

            foreach (var spec in HomeViews)
            {
                var sample = dresser.HomeFitSamples.FirstOrDefault(x => x.Key == spec.Key);
                if (sample.Key == null) continue;
                dresser.FrameHomeFixture(camera,sample);
                await CaptureShopView(output,spec.File);
            }
        }

        private static readonly (string Key,string File)[] HomeViews = { ("home-hob","06-kitchen"), ("home-shower","07-bath"),
            ("home-washer","08-laundry"), ("dining_plate","09-dining"), ("keyboard_mouse","10-study") };

    }

    public sealed partial class GodotInteriorDresser
    {
        internal object CheckHomeSeats()
        {
            float maxError = 0;
            var rotation = Basis.FromEuler(new Vector3(0,_activeYawRad,0));
            foreach (var id in _homeSeatedRooms)
            {
                var chair = HomeFitSamples.First(x => x.RoomId == id && x.Key is "dining_chair" or "office_chair" or "sofa_3seat" or "sofa_2seat");
                var type = chair.Key switch { "dining_chair" => GodotInteriorSocketType.Sit_Eat, "office_chair" => GodotInteriorSocketType.Sit_DeskWork, _ => GodotInteriorSocketType.Sit_WatchTV };
                var socket = _activeSockets.First(s => s.RoomId == id && s.FloorLevel == ActiveStoreyIndex && s.SocketType == type);
                var expected = _activeGroundOrigin + rotation * new Vector3(chair.X,GetPropFloorBaseY(),chair.Z);
                float distance = socket.WorldPosition.DistanceTo(expected);
                var heading = rotation * Basis.FromEuler(new Vector3(0,Mathf.DegToRad(chair.Facing),0)) * Vector3.Back;
                if (distance > .08f || heading.Dot(socket.WorldForward) < .99f)
                    throw new InvalidDataException($"{id}: fitted chair socket moved {distance} metres");
                maxError = MathF.Max(maxError,distance);
            }
            return new { fittedSeatSockets = _homeSeatedRooms.Count, maxErrorM = maxError };
        }

        internal void FrameHomeFixture(Camera3D camera, HomeFitSample sample)
        {
            float pitch = sample.Key == "home-shower" ? 0.60f : 0.84f;
            float range = sample.Key switch { "home-hob" => 1.95f, "home-shower" => 2.65f,
                "home-washer" => 1.72f, "dining_plate" => 2.7f, _ => 2.35f };
            var anchorKey = sample.Key switch { "home-hob" => "oven", "dining_plate" => "dining_table",
                "keyboard_mouse" => "office_desk", _ => sample.Key };
            var anchor = HomeFitSamples.First(x => x.Key == anchorKey && x.RoomId == sample.RoomId);
            var frame = Basis.FromEuler(new Vector3(0,_activeYawRad,0));
            var axes = frame * Basis.FromEuler(new Vector3(0,Mathf.DegToRad(anchor.Facing),0));
            var center = _activeGroundOrigin + frame * new Vector3(anchor.X,GetPropFloorBaseY()+anchor.Height*.52f,anchor.Z);
            if (anchorKey == "office_desk" || anchorKey == "dining_table") center += axes.Z*.30f;
            var dir = (axes.Z * .98f + axes.X*.52f + Vector3.Up*pitch).Normalized();
            camera.Size = range;
            camera.Position = center + dir*3.0f;
            camera.Near = 1.55f;
            camera.LookAt(center);
        }
    }
}
