// A navigable copy of the authored room graph, with physical door positions and paired stair landings.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed class KitVisitorPlan
    {
        internal sealed class Room(int level, KitRoom source)
        {
            internal int Level { get; } = level;
            internal KitRoom Source { get; } = source;
            internal string Label => string.IsNullOrWhiteSpace(Source.Label) ? Source.Role ?? Source.Id : Source.Label;
            internal readonly List<Link> Links = new();
            internal Link ExitStep;
        }

        internal sealed record Link(Room To, Vector2 At, Vector2 Arrive, string Kind);
        internal readonly SortedDictionary<int,KitFloorPlan> Floors = new();
        internal readonly Dictionary<(int,string),Room> Rooms = new();
        internal readonly string Kit;
        internal int ExitCount { get; private set; }
        internal int ConnectedStairs { get; private set; }

        internal KitVisitorPlan(KitGroundFloor kit)
        {
            Kit = kit.KitId;
            Floors.Add(0,kit);
            foreach (var floor in kit.UpperFloors ?? Array.Empty<KitUpperFloor>()) Floors.TryAdd(floor.Level,floor);
            foreach (var pair in Floors) RegisterRooms(pair.Key,pair.Value);
            foreach (var room in Rooms.Values) ConnectPassages(room);
            foreach (var stair in kit.Stairs ?? Array.Empty<KitStair>()) ConnectStair(stair);
            FindExitSteps(kit);
        }

        private void RegisterRooms(int level, KitFloorPlan floor)
        {
            foreach (var room in floor.Rooms ?? Array.Empty<KitRoom>())
                if (room.Id != null && room.Rects is { Length: > 0 }) Rooms.TryAdd((level,room.Id),new Room(level,room));
        }

        internal Room At(int floor, Vector2 pos)
        {
            if (!Floors.TryGetValue(floor,out var plan)) return null;
            var r = KitDoorNotices.RoomAt(plan,new(pos.X,0,pos.Y));
            return r?.Id != null && Rooms.TryGetValue((floor,r.Id),out var room) ? room : null;
        }

        private void ConnectPassages(Room room)
        {
            foreach (var passage in room.Source.Passages ?? Array.Empty<KitPassage>())
            {
                if (passage.To == null || !Rooms.TryGetValue((room.Level,passage.To),out var to) || to == room) continue;
                var at = new Vector2(passage.X,passage.Z);
                Connect(room,to,at,at,passage.Kind ?? "passage");
            }
        }

        private void ConnectStair(KitStair stair)
        {
            if (stair.BottomLanding is not { Length: 4 } || stair.TopLanding is not { Length: 4 }) return;
            static Vector2 Mid(float[] r) => new((r[0]+r[2])*.5f,(r[1]+r[3])*.5f);
            var from = Mid(stair.BottomLanding);
            var to = Mid(stair.TopLanding);
            var lower = At(stair.FromLevel,from);
            var upper = At(stair.ToLevel,to);
            if (lower == null || upper == null) return;
            Connect(lower,upper,from,to,"stairs");
            ConnectedStairs++;
        }

        private static void Connect(Room a, Room b, Vector2 at, Vector2 arrive, string kind)
        {
            foreach (var link in a.Links)
                if (link.To == b && link.At.IsEqualApprox(at) && link.Arrive.IsEqualApprox(arrive)) return;
            a.Links.Add(new(b,at,arrive,kind));
            b.Links.Add(new(a,arrive,at,kind));
        }

        private void FindExitSteps(KitGroundFloor kit)
        {
            var queue = new Queue<Room>();
            foreach (var door in kit.Thresholds)
            {
                if (door.Profile == "sectional") continue;
                var point = new Vector2(door.X,door.Z);
                var room = At(0,point - new Vector2(door.Nx,door.Nz)*.38f);
                if (room == null) continue;
                ExitCount++;
                if (room.ExitStep != null) continue;
                room.ExitStep = new(null,point,point,door.Kind=="arch" ? "open exit" : "exit");
                queue.Enqueue(room);
            }
            while (queue.TryDequeue(out var room)) Visit(room,queue);
        }

        private static void Visit(Room from, Queue<Room> queue)
        {
            foreach (var edge in from.Links)
            {
                if (edge.To.ExitStep != null) continue;
                edge.To.ExitStep = new(from,edge.Arrive,edge.At,edge.Kind);
                queue.Enqueue(edge.To);
            }
        }

        internal static List<(Room From, Link Step)> Route(Room start)
        {
            var result = new List<(Room,Link)>();
            for (var room = start; room?.ExitStep is { } step; room = step.To) result.Add((room,step));
            return result;
        }

        // Breadth-first over surveyed openings. The predecessor keeps the physical side of each door.
        internal static List<(Room From,Link Step)> Between(Room start,Room target)
        {
            List<(Room From,Link Step)> result=new();
            if (start==null || target==null || start==target) return result;
            Dictionary<Room,(Room From,Link Step)> previous=new() { [start]=default };
            Queue<Room> queue=new();
            queue.Enqueue(start);
            while (queue.TryDequeue(out var from) && !previous.ContainsKey(target))
                foreach (var edge in from.Links)
                    if (previous.TryAdd(edge.To,(from,edge))) queue.Enqueue(edge.To);
            if (!previous.ContainsKey(target)) return result;
            for (var room=target;room!=start;room=previous[room].From) result.Add(previous[room]);
            result.Reverse();
            return result;
        }

        internal static string LevelName(int level) => level == 0 ? "Ground" : $"Floor {level}";
    }
}
