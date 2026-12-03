// Place interactive leaves and collision gaps at the same transformed openings the city draws.
using System.Collections.Generic;
using ZomberaOrchHub.WorldSim;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotKitBuildingStreamer
    {
        private readonly ActiveEntranceMask _entrances = new();

        internal string ArchitectureFingerprint => _lib.ArchitectureFingerprint;

        internal bool TryGetArchitecture(int idx, out KitGroundFloor floor, out Godot.Transform3D transform, out string kit)
        {
            transform = Godot.Transform3D.Identity;
            if (!TryGetKitPlan(idx, out floor, out kit, out var rec)) return false;
            FitEntryFoundation(rec);
            transform = KitTransform(rec);
            return true;
        }

        internal bool HasAuthoredShopfront(int idx) => TryGetKitPlan(idx, out var floor, out _, out _) &&
            floor.Signs is { Length: > 0 } && floor.Doors is { Length: > 0 };

        internal bool TryGetKitPlan(int idx, out KitGroundFloor floor, out string kit, out int rec)
        {
            floor = null;
            kit = "";
            rec = -1;
            if (_scene?.Buildings == null || (uint)idx >= (uint)_scene.Buildings.Count) return false;
            rec = FindRecordCached(_scene, idx);
            if (rec < 0 || _suppressed[rec] || _assign[rec].Kit < 0) return false;
            kit = _lib.Entries[_assign[rec].Kit].Name;
            return _lib.GroundFloors.TryGetValue(kit, out floor);
        }

        internal bool TryGetEntryBounds(int index, out ResolvedKitBounds bounds)
        {
            bounds = default;
            if (!TryGetArchitecture(index, out var floor, out var xf, out _)) return false;
            if (floor.Doors.Length == 0 || floor.Outlines.Length == 0) return false;
            var min = new Godot.Vector2(float.PositiveInfinity,float.PositiveInfinity);
            var max = -min;
            foreach (var ring in floor.Outlines)
                foreach (var point in ring)
                {
                    var at = new Godot.Vector2(point[0],point[1]);
                    min = min.Min(at);
                    max = max.Max(at);
                }
            var center = (min+max)*0.5f;
            var origin = xf * new Godot.Vector3(center.X,floor.Doors[0].Y,center.Y);
            origin.Y -= GodotInteriorDresser.DefaultInteriorFloorTopY;
            bounds = new(origin,(max.X-min.X)*xf.Basis.X.Length(),(max.Y-min.Y)*xf.Basis.Z.Length(),
                Godot.Mathf.Atan2(xf.Basis.Z.X,xf.Basis.Z.Z));
            return true;
        }

        internal bool FitAuthoredEntrances(LoadedWorldSimScene scene, EnterableBuildingProxy proxy)
        {
            if (scene?.Buildings == null || (uint)proxy.BuildingIndex >= (uint)scene.Buildings.Count) return false;
            int rec = FindRecordCached(scene, proxy.BuildingIndex);
            if (rec < 0 || _suppressed[rec] || _assign[rec].Kit < 0) return false;
            FitEntryFoundation(rec);
            var name = _lib.Entries[_assign[rec].Kit].Name;
            if (!_lib.GroundFloors.TryGetValue(name, out var floor)) return false;
            KitFloorPlan plan = proxy.StoreyLevel > 0 ? floor.GetUpperFloor(proxy.StoreyLevel) : floor;
            return plan != null && FitEntranceVisuals(_lib, _assign[rec].Kit, plan, KitTransform(rec), proxy);
        }

        internal static bool FitEntranceVisuals(GodotKitLibrary library, int kit, KitFloorPlan floor,
            Godot.Transform3D transform, EnterableBuildingProxy proxy)
        {
            if (!AuthoredBuildingPerimeter.TryFit(floor, transform, proxy)) return false;
            for (int i = 0; i < floor.Doors.Length; i++)
            {
                var d = floor.Doors[i];
                proxy.Doors[i].AuthoredLeaf = HouseDoorLeafBatch.Extract(library, kit,
                    new Godot.Vector3(d.X, d.Y, d.Z), new Godot.Vector3(d.Nx, 0f, d.Nz),
                    d.Width, d.Height, d.Profile, d.Axis, d.Split);
            }
            return true;
        }

        internal void UpdateActiveEntranceMasks(IReadOnlyList<EnterableBuildingProxy> proxies)
        {
            _maskProxies = proxies;
            StreamWindowDamage(_host?.CameraController?.TargetXZ ?? _lastFocus, false);
            _entrances.Sync(proxies, _mat, _windowOpenings, _windowMaskRevision);
        }
    }
}
