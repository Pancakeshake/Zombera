// Exercises the same fitted proxy and wall spans used for player entry under rotated, nonuniform lot scaling.
using System;
using System.Collections.Generic;
using System.IO;
using Godot;

namespace Zombera.GodotSpike
{
    internal static class HouseKitEntranceReview
    {
        internal static bool IsResidential(string id) =>
            id.StartsWith("house-", StringComparison.Ordinal) || id.StartsWith("townhouse-", StringComparison.Ordinal) ||
            id.StartsWith("apartment", StringComparison.Ordinal) || id.StartsWith("semi-detached", StringComparison.Ordinal) ||
            id.StartsWith("terrace-", StringComparison.Ordinal);

        internal static int Check(string id, KitGroundFloor floor)
        {
            if (floor?.Doors is not { Length: > 0 }) return 0;
            var basis = new Basis(Vector3.Up, 0.61f).ScaledLocal(new Vector3(0.84f, 1.08f, 1.17f));
            var transform = new Transform3D(basis, new Vector3(310.6f, 14.2f, -198.4f));
            var proxy = new EnterableBuildingProxy { Origin = transform.Origin, YawRad = -0.96f };
            if (!AuthoredBuildingPerimeter.TryFit(floor, transform, proxy))
                throw new InvalidDataException($"{id} has invalid perimeter or doorway metadata.");
            var walls = new List<WallCollisionSegment>();
            proxy.Perimeter.AppendWalls(proxy, walls);
            if (walls.Exists(w => w.IsDoorwayOpen)) throw new InvalidDataException($"{id} starts with an open gap.");
            for (int i = 0; i < proxy.Doors.Count; i++)
                CheckDoor(id, proxy, floor.Doors[i], i, transform, walls);
            CheckWindows(id, floor, proxy, transform);
            return proxy.Doors.Count;
        }

        private static void CheckWindows(string id, KitGroundFloor floor, EnterableBuildingProxy proxy, Transform3D transform)
        {
            if (floor.Windows == null) return;
            if (proxy.Windows.Count != floor.Windows.Length)
                throw new InvalidDataException($"{id} lost a ground-floor window.");
            for (int i = 0; i < floor.Windows.Length; i++)
            {
                var source = floor.Windows[i];
                var pane = proxy.Windows[i];
                var bottom = transform * new Vector3(source.X, source.Y, source.Z);
                if (!bottom.IsEqualApprox(pane.WorldPos + Vector3.Up * pane.SillY))
                    throw new InvalidDataException($"{id} window {i} is displaced from the glazing.");
            }
        }

        private static void CheckDoor(string id, EnterableBuildingProxy proxy, KitEntrance source, int index,
            Transform3D transform, List<WallCollisionSegment> walls)
        {
            var door = proxy.Doors[index];
            var local = new Vector3(source.X, source.Y, source.Z);
            var tangent = new Vector3(-source.Nz, 0, source.Nx).Normalized();
            float width = (transform * (local + tangent * source.Width)).DistanceTo(transform * local);
            var normal = (transform.Basis.Inverse().Transposed() * new Vector3(source.Nx, 0, source.Nz)).Normalized();
            var exposed = new Basis(Vector3.Up, proxy.YawRad + door.LocalYawRad) * Vector3.Forward;
            if (!door.WorldPos.IsEqualApprox(transform * local) || !proxy.LocalToWorld(door.LocalPos).IsEqualApprox(door.WorldPos) ||
                Mathf.Abs(door.WidthM - width) > 0.001f || Mathf.Abs(door.HeightM - source.Height * transform.Basis.Y.Length()) > 0.001f ||
                normal.Dot(exposed) < 0.999f)
                throw new InvalidDataException($"{id} door {index} lost its authored transform.");
            door.State = EnterableDoorState.Open;
            walls.Clear();
            proxy.Perimeter.AppendWalls(proxy, walls);
            door.State = EnterableDoorState.Closed;
            if (walls.FindAll(w => w.IsDoorwayOpen).Count != 1)
                throw new InvalidDataException($"{id} door {index} did not release exactly one collision span.");
            var span = walls.Find(w => w.IsDoorwayOpen);
            var position = new Vector2(door.WorldPos.X, door.WorldPos.Z);
            var nearest = Geometry2D.GetClosestPointToSegment(position, new Vector2(span.Ax, span.Az), new Vector2(span.Bx, span.Bz));
            if (nearest.DistanceTo(position) > 0.45f)
                throw new InvalidDataException($"{id} door {index} opens a wall {nearest.DistanceTo(position):F2} m away.");
        }
    }
}
