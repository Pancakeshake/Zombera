// Places each household amenity only in the space named for it in the authored plan.
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private string PlaceHomeAmenity(HomeRoom fit)
        {
            var room = fit.Room;
            string name = _logicalRoomIds.GetValueOrDefault(room.RoomId, room.RoomId);
            var source = _selectedPlan?.Rooms == null ? null : System.Array.Find(_selectedPlan.Rooms, r => r.Id == name);
            string label = (source?.Label ?? name).ToLowerInvariant();
            string role = source?.Role ?? room.Role;
            var service = FitResidentService(fit,role,label);
            if (service != null) return service;
            var (key,size,pad) = SelectHomeAmenity(role,label,name);
            if (key == null) return null;
            if (FitStation(fit,key,size,pad,false,out _))
            {
                FitSharedActivity(fit,role,label);
                return key;
            }
            if (key == "home-linen" && FitStation(fit,key,new(.68f,1.16f,.31f),pad,false,out _)) return key;
            return null;
        }

        private (string,Vector3,float) SelectHomeAmenity(string role,string label,string id)
        {
            return role switch
            {
                _ when label.Contains("mail") || label.Contains("parcel") => ("home-mailboxes",new(1.36f,1.61f,.46f),.36f),
                _ when label.Contains("cycle") || id.Contains("bike") => ("home-cycle-rack",new(1.75f,.90f,.40f),.36f),
                _ when label.Contains("refuse") || label.Contains("bin store") || id.Contains("_bins") => ("home-recycling",new(1.16f,.91f,.58f),.38f),
                _ when label.Contains("pantry") => ("home-pantry",new(1,1.61f,.37f),.31f),
                _ when label.Contains("linen") => ("home-linen",new(.85f,1.44f,.38f),.30f),
                "Garage" => ("home-repair-bench",new(1.47f,1.51f,.58f),.36f),
                "Workshop" when label.Contains("studio") => ("home-easel",new(.82f,1.55f,.55f),.35f),
                _ when label.Contains("music") => ("home-upright-piano",new(1.40f,1.36f,.714f),.32f),
                "Gym" => ("home-treadmill",new(.75f,1.15f,1.49f),.48f),
                "Entry" when _authoredKitId.StartsWith("house") || label.Contains("boot") => ("home-boot-bench",new(1.16f,1.58f,.42f),.32f),
                _ => default
            };
        }

        private void FitChildPlayShelf(CutawayRoomInfo room, Basis rot, Vector3 origin, float maxX, float maxZ)
        {
            if (!RoomNamed(room,"child")) return;
            var fit = new HomeRoom(room,rot,origin,maxX,maxZ);
            FitStation(fit,"home-play-shelf",new(.624f,.69f,.288f),.25f,false,out _);
        }

        private string FitMediaRoom(HomeRoom fit)
        {
            string key = "sofa_3seat";
            if (!FitStation(fit,key,new(2.04f,.90f,.88f),.31f,false,out var sofa))
            {
                key = "sofa_2seat";
                if (!FitStation(fit,key,new(1.51f,.87f,.84f),.31f,false,out sofa)) return null;
            }
            if (FitFacingScreen(fit,sofa))
                BindHomeSeat(fit,key,sofa.At,sofa.Front);
            foreach (float offset in ScreenOffsets)
                if (EmitHome(fit,"coffee_table",sofa.Offset(offset,sofa.Size.Z*.5f+1.17f),0f,sofa.Yaw,new(.95f,.45f,.52f))) break;
            return key;
        }

        private static readonly float[] ScreenOffsets = { 0f,-.38f,.38f,-.72f,.72f };

        private bool FitFacingScreen(HomeRoom fit, HomeStation sofa)
        {
            var room = fit.Room;
            var face = sofa.Front;
            var consoleSize = new Vector3(1.76f,.438f,.535f);
            var screenSize = new Vector3(1.08f,.64f,.21f);
            var consoleBounds = _propLibrary.FittedSize(_loader.ResolvePropId("media_console"),consoleSize);
            var viewingWall = new Vector2(face.X > 0 ? room.MaxX : room.MinX,face.Y > 0 ? room.MaxZ : room.MinZ);
            float distance = (viewingWall-sofa.At).Dot(face)-.26f-consoleSize.Z*.5f;
            if (distance < 1.6f) return false;
            foreach (float offset in ScreenOffsets)
            {
                if (Mathf.Abs(offset) > distance*.32f) continue;
                var at = sofa.Offset(offset,distance);
                float yaw = sofa.Yaw+180f;
                if (!EmitHome(fit,"media_console",at,0f,yaw,consoleSize)) continue;
                return EmitHome(fit,"tv_oled",at,consoleBounds.Y+.003f,yaw,screenSize);
            }
            return false;
        }
    }
}
