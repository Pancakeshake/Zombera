// Fits shared bedroom cabinets and keeps a walkable approach to the cabinet face and bed.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private const float BedroomPathRadius = 0.28f;
        private readonly Dictionary<string, Rect2> _roomBeds = new(StringComparer.Ordinal);
        internal readonly Dictionary<string, string> BedroomStorage = new(StringComparer.Ordinal);
        private readonly record struct BedroomRoute(Vector2 Start, Vector2 Bend, Vector2 End);
        private readonly List<BedroomRoute> _bedroomRoutes = new(12);

        private string PlaceBedroom(CutawayRoomInfo room, PlaceFixture place)
        {
            bool child = _authoredKitId.Length > 0 && RoomNamed(room,"child");
            var bed = child && place("bed_single",new(.92f,.86f,1.92f)) ? "bed_single" :
                place("bed_double", new(1.48f, 0.95f, 2.0f)) ? "bed_double" :
                place("bed_single", new(0.92f, 0.86f, 1.92f)) ? "bed_single" : null;
            if (bed == null) return null;
            if (_occupiedBoxes.Count > 0)
            {
                var b = _occupiedBoxes[^1];
                _roomBeds[room.RoomId] = new(b.MinX, b.MinZ, b.MaxX - b.MinX, b.MaxZ - b.MinZ);
            }
            if (_authoredKitId.Length == 0) place("nightstand", new(0.46f, 0.54f, 0.44f), 2);
            return bed;
        }

        private void FitBedroomStorage(Basis rot, Vector3 origin, float maxX, float maxZ)
        {
            if (!_activeBuildingIsResidential || _authoredKitId.Length == 0) return;
            foreach (var room in _activeRooms)
            {
                if (!_roomBeds.TryGetValue(room.RoomId, out var bed)) continue;
                if (!FitCabinet(room, bed, "wardrobe_oak", new(1.42f, 1.95f, 0.58f), rot, origin, maxX, maxZ))
                    FitCabinet(room, bed, "wardrobe_compact", new(0.82f, 1.0f, 0.44f), rot, origin, maxX, maxZ);
                FitChildPlayShelf(room,rot,origin,maxX,maxZ);
                FitGuestLuggage(room,rot,origin,maxX,maxZ);
                TryPlaceFixtureInRoom("nightstand", new(0.46f, 0.54f, 0.44f), 2, 0f, room, rot, origin, maxX, maxZ);
            }
        }

        private bool FitCabinet(CutawayRoomInfo room, Rect2 bed, string key, Vector3 size, Basis rot, Vector3 origin, float maxX, float maxZ)
        {
            foreach (var yaw in FixtureAngles)
            {
                var face = new Vector2(Mathf.Sin(Mathf.DegToRad(yaw)), Mathf.Cos(Mathf.DegToRad(yaw))).Round();
                bool alongX = face.X == 0;
                var half = (alongX ? new Vector2(size.X, size.Z) : new Vector2(size.Z, size.X)) * 0.5f;
                var min = new Vector2(room.MinX, room.MinZ) + half + Vector2.One * 0.24f;
                var max = new Vector2(room.MaxX, room.MaxZ) - half - Vector2.One * 0.24f;
                if (min.X > max.X || min.Y > max.Y) continue;
                foreach (var f in FixtureFractions)
                {
                    var at = min.Lerp(max, f);
                    if (alongX) at.Y = face.Y > 0 ? min.Y : max.Y;
                    else at.X = face.X > 0 ? min.X : max.X;
                    var cabinet = new Rect2(at - half, 2f * half);
                    var pad = at + face * (size.Z * 0.5f + 0.37f);
                    if (!TryBedroomPath(room, pad, cabinet, out var access) || !TryBedsidePath(room, bed, cabinet, out var bedside)) continue;
                    if (!TryEmitRealPropInRoom(key, rot, origin, at.X, 0f, at.Y, yaw, size, room.CenterX, room.CenterZ,
                        room.Width, room.Depth, maxX, maxZ, exactPosition: true)) continue;
                    BedroomStorage[room.RoomId] = key;
                    KeepBedroomPath(access);
                    KeepBedroomPath(bedside);
                    return true;
                }
            }
            return false;
        }

        private bool TryBedsidePath(CutawayRoomInfo room, Rect2 bed, Rect2 cabinet, out BedroomRoute route)
        {
            bool longZ = bed.Size.Y >= bed.Size.X;
            var side = (longZ ? Vector2.Right : Vector2.Down) * ((longZ ? bed.Size.X : bed.Size.Y) * 0.5f + 0.36f);
            return TryBedroomPath(room, bed.GetCenter() + side, cabinet, out route)
                || TryBedroomPath(room, bed.GetCenter() - side, cabinet, out route);
        }

        private bool TryBedroomPath(CutawayRoomInfo room, Vector2 dest, Rect2 cabinet, out BedroomRoute route)
        {
            route = default;
            var min = new Vector2(room.MinX, room.MinZ) + Vector2.One * BedroomPathRadius;
            var max = new Vector2(room.MaxX, room.MaxZ) - Vector2.One * BedroomPathRadius;
            if (dest != dest.Clamp(min, max)) return false;
            var owner = _logicalRoomIds.GetValueOrDefault(room.RoomId, room.RoomId);
            foreach (var link in _authoredPassages)
            {
                if ((link.From != owner && link.To != owner) || !room.Contains(link.Anchor.X, link.Anchor.Y, 0.12f)) continue;
                var start = link.Anchor.Clamp(min, max);
                if (TryBedroomTurn(start, new(dest.X, start.Y), dest, cabinet, out route)) return true;
                if (TryBedroomTurn(start, new(start.X, dest.Y), dest, cabinet, out route)) return true;
            }
            return false;
        }

        private bool TryBedroomTurn(Vector2 start, Vector2 bend, Vector2 dest, Rect2 cabinet, out BedroomRoute route)
        {
            route = new(start, bend, dest);
            return BedroomLaneClear(start, bend, cabinet) && BedroomLaneClear(bend, dest, cabinet);
        }

        private bool BedroomLaneClear(Vector2 a, Vector2 b, Rect2 cabinet)
        {
            var lane = new Rect2(a, b-a).Abs().Grow(BedroomPathRadius);
            if (cabinet.HasArea() && lane.Intersects(cabinet)) return false;
            var center = lane.GetCenter();
            return !OverlapsAnyOccupied(center.X, center.Y, lane.Size.X * 0.5f, lane.Size.Y * 0.5f, 0f);
        }

        private void KeepBedroomPath(BedroomRoute route)
        {
            _bedroomRoutes.Add(route);
            _walkwayCorridors.Add((route.Start.X, route.Start.Y, route.Bend.X, route.Bend.Y, BedroomPathRadius));
            _walkwayCorridors.Add((route.Bend.X, route.Bend.Y, route.End.X, route.End.Y, BedroomPathRadius));
        }

        internal int BlockedBedroomRoutes()
        {
            int blocked = 0;
            foreach (var route in _bedroomRoutes)
                if (!BedroomLaneClear(route.Start, route.Bend, default) || !BedroomLaneClear(route.Bend, route.End, default)) blocked++;
            return blocked;
        }
    }
}
