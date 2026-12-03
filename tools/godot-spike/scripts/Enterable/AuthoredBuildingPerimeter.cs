// Transforms the baked ground-floor perimeter once when an enterable building streams in.
using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    internal sealed partial class AuthoredBuildingPerimeter
    {
        internal bool HasWindowAnchors { get; private set; }

        private readonly record struct Span(Vector2 Start, Vector2 End, int Door = -1, int Window = -1);
        private readonly record struct Gap(float Start, float End, int Door, int Window);
        private enum Aperture { Door, Window, Passage }
        private readonly List<Span> _spans = new();
        private readonly List<(Vector2[] Points, bool Hole)> _rings = new();

        internal static bool TryFit(KitFloorPlan floor, Transform3D transform, EnterableBuildingProxy proxy)
        {
            if (floor?.Outlines is not { Length: > 0 } || floor.Doors == null) return false;
            if (floor is not KitUpperFloor && floor.Thresholds.Length == 0) return false;
            var perimeter = new AuthoredBuildingPerimeter();
            var entrances = new List<EnterableDoorRecord>(floor.Doors.Length);
            for (int i = 0; i < floor.Doors.Length; i++)
            {
                var source = floor.Doors[i];
                if (!ValidEntrance(floor, source)) return false;
                perimeter.HasVehicleBays |= source.Profile == "sectional";
                entrances.Add(PlaceDoor(source, transform, proxy, i));
            }
            if (floor.Windows != null && Array.Exists(floor.Windows, w => !ValidEntrance(floor, w))) return false;
            if (floor.ExteriorPassages != null && Array.Exists(floor.ExteriorPassages, p => !ValidEntrance(floor,p))) return false;
            perimeter.AddRings(floor.Outlines, false, floor, transform);
            perimeter.AddRings(floor.Holes, true, floor, transform);
            if (perimeter._spans.Count == 0) return false;
            proxy.Perimeter = perimeter;
            proxy.Doors.AddRange(entrances);
            perimeter.HasWindowAnchors = floor.Windows != null;
            if (perimeter.HasWindowAnchors)
                foreach (var pane in floor.Windows) AddWindow(pane, transform, proxy, floor as KitUpperFloor);
            return true;
        }

        private static bool ValidEntrance(KitFloorPlan floor, KitEntrance door)
        {
            if (door == null || !(door.Width > 0 && door.Height > 0)) return false;
            var rings = door.Component < 0 ? floor.Holes : floor.Outlines;
            int index = door.Component < 0 ? -1 - door.Component : door.Component;
            return rings != null && index >= 0 && index < rings.Length && door.Segment >= 0 &&
                rings[index] != null && door.Segment < rings[index].Length && door.Nx * door.Nx + door.Nz * door.Nz > 0.5f;
        }

        private readonly record struct OpeningFrame(Vector3 Base, float LocalYaw, float Width, float Height);

        private static OpeningFrame TransformOpening(KitEntrance opening, Transform3D xf, float yaw)
        {
            var world = xf * new Vector3(opening.X, opening.Y, opening.Z);
            var span = xf.Basis * new Vector3(-opening.Nz, 0f, opening.Nx);
            var outward = (xf.Basis.Inverse().Transposed() * new Vector3(opening.Nx, 0f, opening.Nz)).Normalized();
            return new(world, Mathf.Atan2(-outward.X, -outward.Z) - yaw,
                span.Length() * opening.Width, xf.Basis.Y.Length() * opening.Height);
        }

        private static EnterableDoorRecord PlaceDoor(KitEntrance door, Transform3D xf, EnterableBuildingProxy proxy, int index)
        {
            var frame = TransformOpening(door, xf, proxy.YawRad);
            return new EnterableDoorRecord
            {
                DoorIndex = index, Label = DoorLabel(door, index), VehicleOpening = door.Profile == "sectional",
                LocalPos = proxy.WorldToLocal(frame.Base), WorldPos = frame.Base,
                LocalYawRad = frame.LocalYaw, WidthM = frame.Width, HeightM = frame.Height,
            };
        }

        private static string DoorLabel(KitEntrance door, int i) => (door.Kind, door.Profile) switch
        {
            (_, "sectional") => "Garage Door",
            ("front_door", _) => "Front Door",
            ("back_door", _) => "Back Door",
            (_, "service") => "Service Door",
            _ => $"Entrance {i + 1}",
        };

        private static void AddWindow(KitEntrance pane, Transform3D xf, EnterableBuildingProxy proxy, KitUpperFloor upper)
        {
            if (pane == null || pane.Width <= 0 || pane.Height <= 0) return;
            var frame = TransformOpening(pane, xf, proxy.YawRad);
            var baseWorld = new Vector3(frame.Base.X, upper == null ? xf.Origin.Y : proxy.Origin.Y, frame.Base.Z);
            proxy.Windows.Add(new EnterableWindowRecord
            {
                WindowIndex = proxy.Windows.Count, Operable = pane.Climbable, HasExteriorLanding = upper == null || HasUpperLanding(upper, xf, pane), LocalPos = proxy.WorldToLocal(baseWorld), WorldPos = baseWorld,
                LocalYawRad = frame.LocalYaw, SillY = frame.Base.Y - baseWorld.Y, WidthM = frame.Width, HeightM = frame.Height,
            });
        }

        private static bool HasUpperLanding(KitUpperFloor upper, Transform3D xf, KitEntrance pane)
        {
            var normal = new Vector3(pane.Nx, 0, pane.Nz);
            var offset = xf.Basis.Inverse() * ((xf.Basis * normal).Normalized() * 1.15f);
            var landing = new Vector2(pane.X + offset.X, pane.Z + offset.Z);
            foreach (var rect in upper.FloorRects ?? Array.Empty<float[]>())
                if (rect.Length == 4 && landing.X >= rect[0] + 0.18f && landing.X <= rect[2] - 0.18f
                    && landing.Y >= rect[1] + 0.18f && landing.Y <= rect[3] - 0.18f) return true;
            return false;
        }

        private void AddRings(float[][][] rings, bool holes, KitFloorPlan floor, Transform3D xf)
        {
            if (rings == null) return;
            for (int ring = 0; ring < rings.Length; ring++)
            {
                var points = rings[ring];
                if (points == null || points.Length < 3 || Array.Exists(points, p => p?.Length != 2)) continue;
                var polygon = Array.ConvertAll(points, p => ProjectPoint(p, xf));
                _rings.Add((polygon, holes));
                for (int i = 0; i < points.Length; i++)
                    AddEdge(polygon[i], polygon[(i + 1) % points.Length], holes ? -1 - ring : ring, i, floor, xf);
            }
        }

        private void AddEdge(Vector2 start, Vector2 end, int ring, int edge, KitFloorPlan floor, Transform3D xf)
        {
            float length = start.DistanceTo(end);
            if (length <= 0.001f) return;
            var along = (end - start) / length;
            var gaps = new List<Gap>();
            Collect(floor.Doors, Aperture.Door);
            Collect(floor.Windows, Aperture.Window);
            Collect(floor.ExteriorPassages, Aperture.Passage);
            gaps.Sort((left,right) => left.Start.CompareTo(right.Start));
            float cursor = 0;
            foreach (var gap in gaps)
            {
                if (gap.Start > cursor) _spans.Add(new(start + along * cursor, start + along * gap.Start));
                if (gap.End > cursor && (gap.Door >= 0 || gap.Window >= 0))
                    _spans.Add(new(start + along * Math.Max(cursor, gap.Start), start + along * gap.End, gap.Door, gap.Window));
                cursor = Math.Max(cursor, gap.End);
            }
            if (cursor < length) _spans.Add(new(start + along * cursor, end));

            void Collect(KitEntrance[] apertures, Aperture kind)
            {
                if (apertures == null) return;
                for (int i = 0; i < apertures.Length; i++)
                {
                    var aperture = apertures[i];
                    if (aperture.Component != ring || aperture.Segment != edge) continue;
                    var position = xf * new Vector3(aperture.X, aperture.Y, aperture.Z);
                    var lateral = xf.Basis * new Vector3(-aperture.Nz, 0, aperture.Nx);
                    float half = aperture.Width * lateral.Length() * 0.5f;
                    float offset = (new Vector2(position.X, position.Z) - start).Dot(along);
                    gaps.Add(new(Mathf.Clamp(offset-half, 0, length), Mathf.Clamp(offset+half, 0, length),
                        kind == Aperture.Door ? i : -1, kind == Aperture.Window ? i : -1));
                }
            }
        }

        internal void AppendSight(EnterableBuildingProxy proxy, List<SightBlockerSegment> destination)
        {
            foreach (var span in _spans)
            {
                if (span.Door >= 0 && !proxy.Doors[span.Door].BlocksMovement) continue;
                var pane = span.Window >= 0 ? proxy.Windows[span.Window] : null;
                bool transparent = pane != null && (pane.State != EnterableWindowState.Barricaded || pane.PlankCount < 3);
                destination.Add(new(span.Start, span.End, transparent));
            }
        }

        private static Vector2 ProjectPoint(float[] point, Transform3D xf)
        {
            var world = xf * new Vector3(point[0], 0f, point[1]);
            return new Vector2(world.X, world.Z);
        }

        private static bool InsideRing(Vector2 point, Vector2[] ring)
        {
            bool inside = false;
            var previous = ring[^1];
            foreach (var next in ring)
            {
                if ((next.Y > point.Y) != (previous.Y > point.Y))
                {
                    float crossing = next.X + (previous.X - next.X) * (point.Y - next.Y) / (previous.Y - next.Y);
                    if (point.X < crossing) inside = !inside;
                }
                previous = next;
            }
            return inside;
        }

        internal bool Contains(Vector2 world, float margin)
        {
            bool inside = false, inHole = false;
            foreach (var ring in _rings)
            {
                if (!InsideRing(world, ring.Points)) continue;
                if (ring.Hole) inHole = true;
                else inside = true;
            }
            bool inFootprint = inside && !inHole;
            if (margin == 0 || inFootprint == (margin > 0)) return inFootprint;
            float tolerance = margin * margin;
            foreach (var span in _spans)
            {
                var nearest = Geometry2D.GetClosestPointToSegment(world, span.Start, span.End);
                if (world.DistanceSquaredTo(nearest) <= tolerance) return margin > 0;
            }
            return inFootprint;
        }

        internal void AppendWalls(EnterableBuildingProxy proxy, List<WallCollisionSegment> walls)
        {
            foreach (var span in _spans)
                walls.Add(new(span.Start.X, span.Start.Y, span.End.X, span.End.Y,
                    BuildingWallSegmentBuilder.ExteriorWallHalfThickM, span.Door >= 0 && !proxy.Doors[span.Door].BlocksMovement)
                    { ExteriorBuildingIndex = span.Door < 0 && span.Window < 0 ? proxy.BuildingIndex : null });
        }
    }
}
