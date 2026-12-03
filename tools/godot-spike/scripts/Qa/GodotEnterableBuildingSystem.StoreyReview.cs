// Verifies transformed stair-storey edges, aperture isolation and sight against the assigned live catalog.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotEnterableBuildingSystem
    {
        internal static void ReviewStoreyPerimeters(string index, string output)
        {
            var library = new GodotKitLibrary(index);
            var xf = new Transform3D(Basis.FromEuler(new(0, 0.37f, 0)) * Basis.FromScale(new(0.84f, 1.08f, 1.12f)), new(52, 7, -23));
            int floors = 0, windows = 0, doors = 0, courtyardRings = 0, changedFootprints = 0, walls = 0, unusualExits = 0;
            foreach (var kit in library.GroundFloors.Values)
            {
                if (kit.UpperFloors.Length == 0) continue;
                var baseProxy = new EnterableBuildingProxy { BuildingIndex = 0, Origin = xf.Origin, YawRad = 0.37f };
                if (!AuthoredBuildingPerimeter.TryFit(kit, xf, baseProxy)) throw new InvalidDataException(kit.KitId);
                foreach (var deck in kit.UpperFloors)
                {
                    var upper = UpperFrame(baseProxy, deck, xf);
                    if (!AuthoredBuildingPerimeter.TryFit(deck, xf, upper)) throw new InvalidDataException($"{kit.KitId} L{deck.Level} perimeter");
                    var segments = new List<WallCollisionSegment>();
                    upper.Perimeter.AppendWalls(upper, segments);
                    if (segments.Count == 0 || upper.Windows.Count != deck.Windows.Length || upper.Doors.Count != deck.Doors.Length)
                        throw new InvalidDataException($"Missing openings in {kit.KitId} L{deck.Level}");
                    if (deck.Windows.Length > 0) VerifyStoreyPaneIsolation(baseProxy, upper);
                    VerifyStoreyDoorSpans(upper);
                    windows += upper.Windows.Count; doors += upper.Doors.Count;
                    unusualExits += upper.Windows.Count(w => w.HasExteriorLanding);
                    courtyardRings += deck.Holes.Length;
                    walls += segments.Count; floors++;
                    if (DifferentFootprint(baseProxy, upper, kit, deck, xf)) changedFootprints++;
                }
            }
            VerifyCourtyardFit(library.GroundFloors["prison"], xf);
            var oldSave = JsonSerializer.Deserialize<WindowChangeSave>("""{"BuildingIndex":37,"WindowIndex":4,"State":2,"PlankCount":0}""");
            if (oldSave.StoreyLevel != 0) throw new InvalidDataException("Legacy save lost ground storey");
            var report = new { legacySaveDefaultsToGround = true, courtyardRegression = "two prison courtyard rings reused as an upper-floor fixture", floors, windows, doors, walls, courtyardRings, changedFootprints, windowsWithExteriorLanding = unusualExits,
                floorIndependentSave = true, inspectionPreservedPhysicalProxy = true };
            File.WriteAllText(Path.Combine(output, "upper-perimeters.json"), JsonSerializer.Serialize(report));
        }

        private static void VerifyCourtyardFit(KitGroundFloor prison, Transform3D xf)
        {
            var deck = new KitUpperFloor { Level = 1, Outlines = prison.Outlines, Holes = prison.Holes,
                Windows = prison.Windows, Doors = prison.Doors, FloorRects = Array.Empty<float[]>() };
            var proxy = new EnterableBuildingProxy();
            if (!AuthoredBuildingPerimeter.TryFit(deck, xf, proxy)) throw new InvalidDataException("Courtyard perimeter could not fit");
            foreach (var ring in deck.Holes)
            {
                var middle = xf * new Vector3(ring.Average(p => p[0]), 0, ring.Average(p => p[1]));
                if (proxy.ContainsXZ(new Vector2(middle.X, middle.Z), 0)) throw new InvalidDataException("Courtyard accepted as interior");
            }
        }

        private static bool DifferentFootprint(EnterableBuildingProxy ground, EnterableBuildingProxy upper, KitGroundFloor kit, KitUpperFloor deck, Transform3D xf)
        {
            var points = kit.Outlines.SelectMany(r => r).Concat(deck.Outlines.SelectMany(r => r)).ToArray();
            float minX = points.Min(p => p[0]), maxX = points.Max(p => p[0]);
            float minZ = points.Min(p => p[1]), maxZ = points.Max(p => p[1]);
            for (float x = minX+0.25f; x < maxX; x += 0.75f)
            for (float z = minZ+0.25f; z < maxZ; z += 0.75f)
            {
                var q = xf * new Vector3(x, 0, z);
                var p = new Vector2(q.X, q.Z);
                if (ground.ContainsXZ(p, 0) != upper.ContainsXZ(p, 0)) return true;
            }
            return false;
        }

        private static void VerifyStoreyDoorSpans(EnterableBuildingProxy upper)
        {
            if (upper.Doors.Count == 0) return;
            var result = new List<WallCollisionSegment>();
            upper.Perimeter.AppendWalls(upper, result);
            if (result.Any(edge => edge.IsDoorwayOpen)) throw new InvalidDataException("Closed balcony doorway admitted movement");
            foreach (var d in upper.Doors) d.State = EnterableDoorState.Open;
            result.Clear();
            upper.Perimeter.AppendWalls(upper, result);
            if (result.Count(edge => edge.IsDoorwayOpen) != upper.Doors.Count) throw new InvalidDataException("Open balcony doorway remained obstructed");
        }

        private static void VerifyStoreyPaneIsolation(EnterableBuildingProxy ground, EnterableBuildingProxy upper)
        {
            var s = new GodotEnterableBuildingSystem();
            s._activeList.Add(ground); s._activeByIdx[0] = ground;
            s.WalkStoreyProxy(upper);
            s.ShowStoreyProxy(null);
            if (s.InteractionProxy(ground) != upper) throw new InvalidDataException("Inspection changed physical target");
            if (ground.Windows.Count > 0 && s.InteractWindow(ground, ground.Windows[0], true, out _))
                throw new InvalidDataException("A stale context menu changed another storey");
            var window = upper.Windows[0];
            var picked = s.FindNearestWindow(window.WorldPos, .02f, out var owner);
            if (picked != window || owner != upper) throw new InvalidDataException("Interaction selected a neighbouring storey");
            var lines = new List<SightBlockerSegment>();
            upper.Perimeter.AppendSight(upper, lines);
            int clear = lines.Count(line => line.IsWindow);
            ApplyWindowState(window, EnterableWindowState.Barricaded, 3);
            s.RecordWindowChange(upper, window);
            s.SaveSnapshot(upper);
            lines.Clear(); upper.Perimeter.AppendSight(upper, lines);
            if (lines.Count(line => line.IsWindow) != clear - 1) throw new InvalidDataException("Barricade failed to block upper sight");
            if (ground.Windows.Count > 0 && ground.Windows[0].State != EnterableWindowState.Intact) throw new InvalidDataException("Ground pane was changed");
            if (s._persisted.Count != 0 || s._windowChanges.ContainsKey((0, 0, 0))) throw new InvalidDataException("Upper state entered ground save slot");
            var change = s._windowChanges[(0, upper.StoreyLevel, 0)];
            if (JsonSerializer.Deserialize<WindowChangeSave>(JsonSerializer.Serialize(change)) != change) throw new InvalidDataException("Floor key lost on serialization");
            s.ApplyWindowStates(upper);
            if (window.State != EnterableWindowState.Barricaded || window.PlankCount != 3) throw new InvalidDataException("Saved upper barricade was lost");
        }
    }
}
