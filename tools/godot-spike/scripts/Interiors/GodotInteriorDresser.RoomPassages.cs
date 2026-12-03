// Uses the authored opening graph for sight, door endpoints and circulation.
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private readonly List<(string From, string To, string Kind, Vector2 Anchor)> _authoredPassages = new();
        private readonly List<Vector2> _authoredEntrances = new();
        private readonly Dictionary<int, List<int>> _openRoomLinks = new();
        private bool _hasAuthoredPassages;

        private void BuildPassageGraph()
        {
            _openRoomLinks.Clear();
            if (!_hasAuthoredPassages) return;
            var groups = new Dictionary<string, int>();
            foreach (var room in _activeRooms)
            {
                if (!_logicalRoomIds.TryGetValue(room.RoomId, out var id)) continue;
                if (groups.TryGetValue(id, out var first)) LinkOpenRooms(first, room.Index);
                else groups[id] = room.Index;
            }
            foreach (var link in _authoredPassages)
                if (link.Kind == "arch") LinkOpenRooms(FindAuthoredCell(link.From, link.Anchor), FindAuthoredCell(link.To, link.Anchor));
        }

        private void BuildAuthoredRoomWalkways()
        {
            var entries = new Dictionary<int, List<Vector2>>();
            void Add(int index, Vector2 anchor)
            {
                if (index < 0) return;
                if (!entries.TryGetValue(index, out var points)) entries[index] = points = new();
                if (!points.Contains(anchor)) points.Add(anchor);
            }
            foreach (var link in _authoredPassages)
            {
                Add(FindAuthoredCell(link.From, link.Anchor), link.Anchor);
                Add(FindAuthoredCell(link.To, link.Anchor), link.Anchor);
            }
            foreach (var anchor in _authoredEntrances)
                Add(FindRoomContainingLocalXZ(anchor.X, anchor.Y, 0.22f), anchor);
            foreach (var item in entries) ReserveAuthoredAisles(_activeRooms[item.Key], item.Value);
        }

        private void ReserveAuthoredAisles(CutawayRoomInfo room, List<Vector2> entries)
        {
            if (room.Role == "Bedroom" && entries.Count == 2)
            {
                var first = entries[0]; var second = entries[1];
                _walkwayCorridors.Add((first.X, first.Y, second.X, second.Y, WalkwayCorridorHalfWidthM));
                return;
            }
            var center = new Vector2(room.CenterX, room.CenterZ);
            foreach (var anchor in entries)
            {
                // The end of a private bedroom aisle is the accessible floor at the side of the
                // bed. Keep its entrance clear; a through-room needs the centre clear between doors.
                var target = room.Role == "Bedroom" && entries.Count == 1
                    ? anchor.MoveToward(center, 0.80f) : center;
                _walkwayCorridors.Add((anchor.X, anchor.Y, target.X, target.Y, WalkwayCorridorHalfWidthM));
            }
        }

        private void LinkOpenRooms(int from, int to)
        {
            if (from < 0 || to < 0 || from == to) return;
            if (!_openRoomLinks.TryGetValue(from, out var a)) _openRoomLinks[from] = a = new();
            if (!_openRoomLinks.TryGetValue(to, out var b)) _openRoomLinks[to] = b = new();
            a.Add(to);
            b.Add(from);
        }

        private int FindAuthoredCell(string id, Vector2 point)
        {
            int best = -1;
            float distance = float.MaxValue;
            foreach (var room in _activeRooms)
            {
                if (!_logicalRoomIds.TryGetValue(room.RoomId, out var owner) || owner != id) continue;
                var nearest = point.Clamp(new Vector2(room.MinX, room.MinZ), new Vector2(room.MaxX, room.MaxZ));
                var delta = point.DistanceSquaredTo(nearest);
                if (delta < distance) { distance = delta; best = room.Index; }
            }
            return best;
        }

        private bool TryGetAuthoredDoorRoomPair(float x, float z, out int roomA, out int roomB)
        {
            roomA = -1; roomB = -1;
            var point = new Vector2(x, z);
            float nearest = 0.35f * 0.35f;
            foreach (var link in _authoredPassages)
            {
                if (link.Kind == "arch") continue;
                float distance = link.Anchor.DistanceSquaredTo(point);
                if (distance > nearest) continue;
                nearest = distance;
                roomA = FindAuthoredCell(link.From, link.Anchor);
                roomB = FindAuthoredCell(link.To, link.Anchor);
            }
            return roomA >= 0 && roomB >= 0;
        }
    }
}
