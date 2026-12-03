// Exercise every released stair in both directions on a rotated, scaled lot with actual slab and landing rectangles.
using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    internal static class KitStairWalkReview
    {
        internal static void Check(KitGroundFloor kit)
        {
            if (kit.Stairs is not { Length: > 0 }) return;
            foreach (var stair in kit.Stairs) CheckFlight(kit, stair);
            GD.Print($"[StairWalk] {kit.KitId} roundtrips={kit.Stairs.Length}");
        }

        private static void CheckFlight(KitGroundFloor kit, KitStair s)
        {
            var dest = kit.GetUpperFloor(s.ToLevel);
            if (dest?.Level != s.ToLevel) throw new InvalidDataException($"{kit.KitId} flight {s.Id} has no destination.");
            var sample = new KitGroundFloor
            {
                GroundY = s.Bottom[1], Rooms = new[]{new KitRoom { Rects = new[]{s.BottomLanding} }},
                UpperFloors = new[]{new KitUpperFloor { Level = 1, BaseY = dest.BaseY, FloorRects = dest.FloorRects }},
                Stairs = new[]{new KitStair { FromLevel = 0, ToLevel = 1, Rect=s.Rect, Bottom=s.Bottom, Top=s.Top,
                    BottomLanding=s.BottomLanding, TopLanding=s.TopLanding, Segments=s.Segments, Landings=s.Landings }}
            };
            var xf = new Transform3D(new Basis(Vector3.Up, .77f) * Basis.FromScale(new Vector3(.87f, 1.17f, 1.13f)), new Vector3(431,12,298));
            var walk = new KitStairTraversal();
            walk.Bind(sample, xf);
            List<Vector3> route = new();
            foreach (var run in KitStairPaths.For(sample).Runs)
            {
                var low = Point(run.Bottom);
                var high = Point(run.Top);
                route.Add(TowardLanding(low, run.BottomLanding));
                route.Add(low);
                route.Add(high);
                route.Add(TowardLanding(high, run.TopLanding));
            }
            if (route.Count == 0) throw new InvalidDataException($"{kit.KitId}/{s.Id} has no physical runs.");
            Trace(walk, route, xf, kit.KitId + "/" + s.Id);
            if (walk.Level != 1) throw new InvalidDataException($"{kit.KitId}/{s.Id} missed the upper deck.");
            CheckUnsupportedExits(walk, dest, xf);
            route.Reverse();
            Trace(walk, route, xf, kit.KitId + "/" + s.Id);
            if (walk.Level != 0) throw new InvalidDataException($"{kit.KitId}/{s.Id} missed the lower deck.");
        }

        private static void CheckUnsupportedExits(KitStairTraversal walk, KitUpperFloor deck, Transform3D xf)
        {
            foreach (var door in deck.Doors ?? Array.Empty<KitEntrance>())
            {
                var local = new Vector3(door.X, deck.BaseY, door.Z);
                var outward = new Vector3(door.Nx, 0f, door.Nz);
                var check = local + outward * .25f;
                if (Array.Exists(deck.FloorRects, r => check.X >= r[0] && check.X <= r[2] && check.Z >= r[1] && check.Z <= r[3])) continue;
                var inside = xf * (local - outward * .15f);
                var outside = xf * check;
                if (walk.Move(new Vector2(inside.X,inside.Z), new Vector2(outside.X,outside.Z)))
                    throw new InvalidDataException($"Unsupported upper exit at {local} allowed walking past the physical slab.");
            }
        }

        private static void Trace(KitStairTraversal walk, List<Vector3> route, Transform3D xf, string id)
        {
            for (int i = 1; i < route.Count; i++)
            {
                var start = xf * route[i-1];
                var end = xf * route[i];
                var prev = new Vector2(start.X,start.Z);
                int n = Math.Max(1,Mathf.CeilToInt(start.DistanceTo(end)/.11f));
                for (int j=1; j<=n; j++)
                {
                    var sample = start.Lerp(end,(float)j/n);
                    var next = new Vector2(sample.X,sample.Z);
                    if (!walk.Move(prev,next) || !walk.TryHeight(next,out float y) || Mathf.Abs(y-sample.Y) > .035f)
                        throw new InvalidDataException($"{id} lost support at route segment {i}, step {j}/{n}.");
                    prev = next;
                }
            }
        }

        private static Vector3 Point(float[] p) => new(p[0],p[1],p[2]);

        private static Vector3 TowardLanding(Vector3 corner, float[] rect)
        {
            var middle = new Vector3((rect[0]+rect[2])*.5f,corner.Y,(rect[1]+rect[3])*.5f);
            return corner.MoveToward(middle,.24f);
        }
    }
}
