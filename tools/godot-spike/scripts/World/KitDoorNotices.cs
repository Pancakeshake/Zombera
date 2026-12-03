// Printed room identification, exit lights and original opening hours fitted to measured wall faces.
using Godot;
using System;
using System.Collections.Generic;
using System.Text.Json;

namespace Zombera.GodotSpike
{
    internal static class KitDoorNotices
    {
        internal readonly record struct Plate(string Code, int Level, Vector3 Center, Vector3 Normal, Vector2 Size);
        private static readonly string[][] Artwork = JsonSerializer.Deserialize<string[][]>(
            FileAccess.GetFileAsString("res://assets/house_surfaces/building-notices.json")) ?? Array.Empty<string[]>();
        private static readonly Dictionary<string,int> Slots = GetSlots();
        internal static string CodeAt(Vector2 uv)
        {
            var pixel = uv * new Vector2(4096,2048);
            if (pixel.X < 1024 || pixel.Y < 1664 || pixel.Y >= 1792) return null;
            int index = (int)(pixel.X-1024)/256 + ((int)(pixel.Y-1664)/64)*12;
            return (uint)index < (uint)Artwork.Length ? Artwork[index][0] : null;
        }
        private static Dictionary<string,int> GetSlots()
        {
            Dictionary<string,int> result = new(StringComparer.Ordinal);
            for (int i=0; i<Artwork.Length; i++) result.Add(Artwork[i][0], i);
            return result;
        }

        internal static List<Plate> Build(KitGroundFloor kit, bool exteriorOnly, List<Vector3> vertices,
            List<Vector3> normals, List<Vector2> keys, List<int> indices)
        {
            var plates = new List<Plate>();
            if (kit == null || !PublicBuilding(kit.KitId)) return plates;
            var walls = new KitNoticeBacking(vertices,normals,keys,indices);
            var glazing = TradePrint(kit.KitId) == null ? null : new KitNoticeBacking(vertices,normals,keys,indices,true);
            foreach (var door in kit.Doors ?? Array.Empty<KitEntrance>())
                FitEntrance(plates, walls, glazing, kit, door, exteriorOnly);
            if (exteriorOnly) return plates;
            FitRooms(plates,walls,kit,0);
            foreach (var floor in kit.UpperFloors ?? Array.Empty<KitUpperFloor>()) FitRooms(plates,walls,floor,floor.Level);
            return plates;
        }

        private static bool PublicBuilding(string kit) => kit != null && !(kit.StartsWith("house-",StringComparison.Ordinal) ||
            kit.StartsWith("townhouse-",StringComparison.Ordinal) || kit is "semi-detached-pair" or "terrace-row" or "garden-shed");

        private static string RoomPrint(string role) => role switch
        {
            "Bathroom" or "Restroom" or "Toilet" => "WC",
            "StaffRoom" or "Staff" => "STAFF", "Treatment" or "ExamRoom" or "Consultation" or "Medical" => "EXAM",
            "Ward" or "PatientWard" => "WARD", "Classroom" => "CLASS", "Library" => "LIB",
            "Office" or "Administration" => "OFFICE", "Reception" => "RECEPTION",
            "Stockroom" => "STORE", "Stairwell" => "STAIR", "Radiology" or "Imaging" => "XRAY", "Auditorium" => "THEATRE", _ => null
        };

        private static string TradePrint(string name) => name switch
        {
            "bakery" => "BAKE", "pharmacy" => "CHEM", "cafe" or "diner" => "CAFE",
            "corner-shop" or "supermarket" or "butcher" => "MARKET",
            "clothing-shop" or "newsagent" or "bottle-shop" or "shopping-mall" => "RETAIL", _ => null
        };

        private static void FitEntrance(List<Plate> plates, KitNoticeBacking walls, KitNoticeBacking glazing, KitGroundFloor kit, KitEntrance door, bool exteriorOnly)
        {
            var n = new Vector3(door.Nx,0,door.Nz);
            if (n.LengthSquared() < .9f || door.Profile == "sectional") return;
            var origin = new Vector3(door.X,door.Y,door.Z);
            var hours = TradePrint(kit.KitId);
            if (hours != null && door.Profile == "storefront" && !FitShopNotice(plates,walls,hours,origin,n,door.Width))
                FitWindowNotice(plates,glazing,hours,origin,n,kit.Windows);
            if (exteriorOnly || RoomAt(kit, origin - n*.38f) == null) return;
            var size = new Vector2(.50f,.145f);
            var target = origin + Vector3.Up*(door.Height + .22f);
            if (walls.Fit(target, -n, size, out var fitted)) plates.Add(new("EXIT",0,fitted,-n,size));
        }

        private static bool FitShopNotice(List<Plate> plates, KitNoticeBacking walls, string code, Vector3 origin,
            Vector3 normal,float width)
        {
            var size = new Vector2(.56f,.18f);
            var mid = origin + Vector3.Up*1.50f;
            var along = Vector3.Up.Cross(normal);
            // A glazed display can extend several metres. Use the nearest solid pier or masonry return.
            for (float offset=width/2 + size.X/2 + .14f; offset<=4.8f; offset+=.19f)
            {
                foreach (int sign in Sides)
                {
                    if (!walls.Fit(mid + along*(sign*offset),normal,size,out var point)) continue;
                    if (!plates.Exists(p => p.Code==code && p.Center.DistanceSquaredTo(point)<1f)) plates.Add(new(code,0,point,normal,size));
                    return true;
                }
            }
            return false;
        }

        private static void FitWindowNotice(List<Plate> plates, KitNoticeBacking glazing, string code, Vector3 origin,
            Vector3 normal, KitEntrance[] windows)
        {
            var size = new Vector2(.56f,.18f);
            float nearest = 4.8f * 4.8f;
            Vector3 chosen = default;
            foreach (var window in windows ?? Array.Empty<KitEntrance>())
            {
                if (window.Kind != "storefront" || normal.X != window.Nx || normal.Z != window.Nz) continue;
                var candidate = new Vector3(window.X, origin.Y+1.50f, window.Z);
                float distance = candidate.DistanceSquaredTo(origin+Vector3.Up*1.50f);
                if (distance >= nearest || !glazing.Fit(candidate,normal,size,out var point)) continue;
                nearest = distance;
                chosen = point;
            }
            if (nearest < 4.8f*4.8f && !plates.Exists(p => p.Code==code && p.Center.DistanceSquaredTo(chosen)<1f))
                plates.Add(new(code,0,chosen,normal,size));
        }

        private static void FitRooms(List<Plate> plates, KitNoticeBacking walls, KitFloorPlan floor, int level)
        {
            foreach (var door in floor.InteriorDoors ?? Array.Empty<KitEntrance>())
            {
                var n = new Vector3(door.Nx,0,door.Nz);
                var basePos = new Vector3(door.X,door.Y,door.Z);
                FitSide(plates,walls,floor,level,door,basePos,n);
                FitSide(plates,walls,floor,level,door,basePos,-n);
            }
        }

        private static void FitSide(List<Plate> plates, KitNoticeBacking walls, KitFloorPlan floor, int level,
            KitEntrance door, Vector3 origin, Vector3 normal)
        {
            var destination = RoomAt(floor, origin - normal*.36f);
            var approach = RoomAt(floor, origin + normal*.36f);
            if (destination == null || approach == null || approach == destination) return;
            var code = RoomPrint(destination.Role);
            if (code != null) FitBeside(plates,walls,code,level,origin + Vector3.Up*1.50f,normal,door.Width,new(.44f,.12f));
        }

        internal static KitRoom RoomAt(KitFloorPlan floor, Vector3 p)
        {
            foreach (var room in floor.Rooms ?? Array.Empty<KitRoom>())
                foreach (var r in room.Rects ?? Array.Empty<float[]>())
                    if (r is { Length: 4 } && p.X >= r[0] && p.X <= r[2] && p.Z >= r[1] && p.Z <= r[3]) return room;
            return null;
        }

        private static void FitBeside(List<Plate> plates, KitNoticeBacking walls, string code, int level,
            Vector3 origin, Vector3 normal, float span, Vector2 size)
        {
            var side = Vector3.Up.Cross(normal) * (span/2 + size.X/2 + .16f);
            foreach (int sign in Sides)
            {
                if (!walls.Fit(origin + side*sign,normal,size,out var point)) continue;
                foreach (var old in plates)
                    if (old.Level == level && old.Normal == normal && old.Center.DistanceSquaredTo(point) < size.X*size.X) return;
                plates.Add(new(code,level,point,normal,size));
                return;
            }
        }
        private static readonly int[] Sides = {1,-1};

        internal static void Append(Plate plate, List<Vector3> v, List<Vector3> normals, List<Vector2> uv,
            List<Color> colors, List<Vector2> keys, List<int> indices)
        {
            int index = Slots[plate.Code], first = v.Count;
            int x0 = 1024 + index%12*256, y0 = 1664 + index/12*64;
            var right = Vector3.Up.Cross(plate.Normal) * (plate.Size.X/2);
            var up = Vector3.Up * (plate.Size.Y/2);
            Vertex(-1,-1); Vertex(-1,1); Vertex(1,1); Vertex(1,-1);
            indices.Add(first); indices.Add(first+1); indices.Add(first+2);
            indices.Add(first); indices.Add(first+2); indices.Add(first+3);

            void Vertex(int x, int y)
            {
                v.Add(plate.Center + right*x + up*y);
                normals.Add(plate.Normal);
                uv.Add(new((x0 + (x < 0 ? 1.5f : 254.5f))/4096f,(y0 + (y > 0 ? 1.5f : 62.5f))/2048f));
                keys.Add(new((int)GodotKitLibrary.Finish.FlatPaint+1,plate.Code == "EXIT" ? 21 : 18));
                colors.Add(new(1,1,1,0));
            }
        }
    }
}
