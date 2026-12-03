// Closed authored fittings disappear only at an aperture taken over by the interactive door.
using System;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private bool ReadAuthoredInteriorDoors(MeshInstance3D cut, Mesh source, Basis invRot, Vector3 origin, float floorY)
        {
            var layout = _selectedPlan;
            if (layout == null)
            {
                if (!KitGroundFloor.ByMesh.TryGetValue(source, out var kit)) return false;
                layout = kit;
            }
            if (layout.InteriorDoors == null) return false;
            var transform = cut.GlobalTransform;
            foreach (var item in layout.InteriorDoors)
            {
                Vector3 center = new(item.X, item.Y, item.Z), outward = new(item.Nx, 0, item.Nz);
                Vector3 local = invRot * (transform * center - origin);
                if (MathF.Abs(local.Y - floorY) > 0.9f) continue;
                var along = invRot * (transform.Basis * (item.Axis == "x" ? Vector3.Right : Vector3.Back));
                var facing = invRot * (transform.Basis * outward);
                float half = item.Width * along.Length() * 0.5f;
                var ext = MathF.Abs(along.X) >= MathF.Abs(along.Z) ? new Vector2(half, 0.08f) : new Vector2(0.08f, half);
                _detectedDoors.Add(new DetectedDoor {
                    MinX = local.X - ext.X, MaxX = local.X + ext.X, MinZ = local.Z - ext.Y, MaxZ = local.Z + ext.Y,
                    MinY = local.Y, MaxY = local.Y + item.Height * transform.Basis.Y.Length(),
                    LocalYaw = MathF.Atan2(-facing.X, -facing.Z),
                    AuthoredLeaf = HouseDoorLeafAsset.Extract(source, center, outward, item.Width, item.Height, item.Profile, item.Axis, item.Split, true)
                });
            }
            return true;
        }

        private bool IsReplacedDoorTriangle(in CutTriVert a, in CutTriVert b, in CutTriVert c, float floorY)
        {
            int role = Mathf.RoundToInt(a.SurfaceKey.Y);
            bool interior = role is 11 or 12 or 16;
            if (!interior && role is not (5 or 14 or 17)) return false;
            var center = (a.L + b.L + c.L) / 3f;
            float height = (a.W.Y + b.W.Y + c.W.Y) / 3f - floorY;
            if (height < -0.15f || height > 2.4f) return false;
            foreach (var opening in _doorCutoutsBuf)
            {
                if (opening.ExteriorOnly == interior) continue;
                float along = opening.AlongX ? center.X : center.Z;
                float across = opening.AlongX ? center.Z : center.X;
                if (MathF.Abs(along - opening.Along) <= opening.HalfW + 0.15f &&
                    MathF.Abs(across - opening.Perp) <= opening.PerpTol + 0.12f) return true;
            }
            return false;
        }

        private void CollectActiveDoorwayCutouts(
            Vector3 groundOrigin, Basis invRot, float minX, float maxX, float minZ, float maxZ)
        {
            _doorCutoutsBuf.Clear();
            if (_activeUsingKitDoors || ActiveCutawayBuildingIndex < 0)
            {
                for (var i = 0; i < _activeInteriorDoors.Count; i++)
                {
                    var d = _activeInteriorDoors[i];
                    var halfW = MathF.Max(0.46f, d.WidthM * 0.48f);
                    _doorCutoutsBuf.Add(new DoorCutoutAperture(
                        d.AlongX ? d.LocalX : d.LocalZ, d.AlongX ? d.LocalZ : d.LocalX, halfW, 0.22f, d.AlongX, false));
                }
            }
            var proxy = _selectedUpperProxy;
            if (proxy == null && _selectedUpper == null && ActiveCutawayBuildingIndex >= 0)
                _host?.EnterableBuildings?.TryGetActiveProxy(ActiveCutawayBuildingIndex, out proxy);
            if (proxy != null)
            {
                for (var i = 0; i < proxy.Doors.Count; i++)
                {
                    var ed = proxy.Doors[i];
                    var loc = invRot * (ed.WorldPos - groundOrigin);
                    var alongX = MathF.Abs(MathF.Cos(ed.LocalYawRad)) >= 0.7f;
                    var onEdge = alongX ? (loc.Z <= minZ + 0.55f || loc.Z >= maxZ - 0.55f) : (loc.X <= minX + 0.55f || loc.X >= maxX - 0.55f);
                    if (!onEdge) continue;
                    var halfW = MathF.Max(0.48f, ed.WidthM * 0.48f);
                    _doorCutoutsBuf.Add(new DoorCutoutAperture(
                        alongX ? loc.X : loc.Z, alongX ? loc.Z : loc.X, halfW, 0.24f, alongX, true));
                }
            }
        }

        private void SavePersistedInteriorDoors(int bIdx)
        {
            if (bIdx < 0 || _activeInteriorDoors.Count == 0) return;
            var arr = new bool[_activeInteriorDoors.Count];
            for (var i = 0; i < arr.Length; i++) arr[i] = _activeInteriorDoors[i].IsOpen;
            _persistedInteriorDoors[(bIdx, ActiveStoreyIndex)] = arr;
        }
    }
}
