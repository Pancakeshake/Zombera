// GodotInteriorDresser.DirectionalCutaway.cs — Full-height directional architectural cutaway:
// Renders far/back exterior walls and non-occluding interior partition walls at full room height
// (~2.85–3.15 m matching StoreyH), dynamically lowering ONLY camera-facing foreground exterior walls
// (dot(wallOutwardXZ, toCameraXZ) > 0.12) and interior walls directly between camera and observer to a
// clean 0.55 m sill — refreshing cleanly on >= 15-deg camera yaw orbits.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private const float FullWallMinHeightM = 2.85f;
        private const float FullWallMaxHeightM = 3.15f;
        private const float ForegroundCutawaySillM = 0.55f;
        private const float CameraWallFacingDotThreshold = 0.12f;
        private const float CameraCutawayYawStepRad = 15f * Mathf.Pi / 180f;

        private readonly HashSet<ulong> _generatedDirectionalMeshIds = new();
        private readonly List<Vector3> _cutVertsBuf = new(2048);
        private readonly List<Vector3> _cutNormsBuf = new(2048);
        private readonly List<Vector2> _cutUvsBuf = new(2048);
        private readonly List<Color> _cutColsBuf = new(2048);
        private float _lastCutawayCamYawRad = float.NaN;
        private bool _lastCutawayFirstPerson;
        private Vector2 _lastCutawayObsLocalXZ = new(float.NaN, float.NaN);

        private static float ResolveFullWallHeightM(float storeyH) =>
            Math.Clamp(storeyH > 0.5f ? storeyH : 3.0f, FullWallMinHeightM, FullWallMaxHeightM);

        private bool IsFirstPersonCameraActive() =>
            _host?.CameraController?.ControlMode == GodotCameraControlMode.FirstPerson;

        private void ResolveDirectionalCameraContext(
            Basis bRot, Vector3 groundOrigin, out Vector2 toCamLocalXZ, out float camDistXZ,
            out Vector2 obsLocalXZ, out bool allowLowering)
        {
            allowLowering = !IsFirstPersonCameraActive();
            var cam = _interiorsRoot != null && _interiorsRoot.IsInsideTree() ? _interiorsRoot.GetViewport()?.GetCamera3D() : null;
            var camDelta = cam != null ? (cam.GlobalPosition - groundOrigin) : new Vector3(12f, 14f, 12f);
            var loc = bRot.Inverse() * new Vector3(camDelta.X, 0f, camDelta.Z);
            camDistXZ = MathF.Sqrt(loc.X * loc.X + loc.Z * loc.Z);
            toCamLocalXZ = camDistXZ > 0.05f ? new Vector2(loc.X / camDistXZ, loc.Z / camDistXZ) : new Vector2(0.707f, 0.707f);
            obsLocalXZ = ResolveActiveObserverLocalXZ(bRot.Inverse(), groundOrigin);
        }

        private static bool ShouldLowerExteriorWall(Vector2 wallOutwardLocalXZ, Vector2 toCamLocalXZ, bool allowLowering) =>
            allowLowering && (wallOutwardLocalXZ.X * toCamLocalXZ.X + wallOutwardLocalXZ.Y * toCamLocalXZ.Y) > CameraWallFacingDotThreshold;

        private static bool ShouldLowerInteriorWall(
            float ax, float az, float bx, float bz, Vector2 obsLocalXZ, Vector2 toCamLocalXZ, float camDistXZ, bool allowLowering)
        {
            if (!allowLowering) return false;
            var maxT = MathF.Min(MathF.Max(camDistXZ, 4f), 26f);
            float sx = bx - ax, sz = bz - az;
            var denom = toCamLocalXZ.X * sz - toCamLocalXZ.Y * sx;
            if (MathF.Abs(denom) > 1e-5f)
            {
                float qx = ax - obsLocalXZ.X, qz = az - obsLocalXZ.Y;
                var t = (qx * sz - qz * sx) / denom;
                var u = (qx * toCamLocalXZ.Y - qz * toCamLocalXZ.X) / denom;
                if (t >= 0.16f && t <= maxT && u >= -0.12f && u <= 1.12f) return true;
            }
            float mx = 0.5f * (ax + bx) - obsLocalXZ.X, mz = 0.5f * (az + bz) - obsLocalXZ.Y;
            var fwd = mx * toCamLocalXZ.X + mz * toCamLocalXZ.Y;
            if (fwd < 0.16f || fwd > maxT) return false;
            var lat = MathF.Abs(mx * -toCamLocalXZ.Y + mz * toCamLocalXZ.X);
            return lat <= 0.85f;
        }

        private bool IsInteriorDoorWallLowered(in CutawayInteriorDoor door, Basis bRot, Vector3 groundOrigin)
        {
            ResolveDirectionalCameraContext(bRot, groundOrigin, out var toCam, out var camDist, out var obsLoc, out var allowLower);
            var halfW = MathF.Max(0.60f, door.WidthM * 0.5f);
            float ax = door.AlongX ? door.LocalX - halfW : door.LocalX;
            float az = door.AlongX ? door.LocalZ : door.LocalZ - halfW;
            float bx = door.AlongX ? door.LocalX + halfW : door.LocalX;
            float bz = door.AlongX ? door.LocalZ : door.LocalZ + halfW;
            return ShouldLowerInteriorWall(ax, az, bx, bz, obsLoc, toCam, camDist, allowLower);
        }

        private void EmitDirectionalProceduralWalls(
            ref int cursor, Basis bRot, Vector3 groundOrigin, float w, float d, float storeyH, string archetype)
        {
            ResolveDirectionalCameraContext(bRot, groundOrigin, out var toCam, out var camDist, out var obsLoc, out var allowLower);
            var wallCol = archetype == "clinic" ? new Color(0.74f, 0.76f, 0.75f)
                : (archetype == "corner-shop" ? new Color(0.71f, 0.65f, 0.58f) : new Color(0.73f, 0.69f, 0.63f));
            var trimCol = new Color(0.28f, 0.30f, 0.34f);
            var fullExtH = ResolveFullWallHeightM(storeyH);
            var fullIntH = MathF.Max(FullWallMinHeightM, fullExtH - 0.05f);
            float hw = w * 0.5f, hd = d * 0.5f;
            const float wt = 0.24f;

            var hL = ShouldLowerExteriorWall(new Vector2(-1f, 0f), toCam, allowLower) ? ForegroundCutawaySillM : fullExtH;
            var hR = ShouldLowerExteriorWall(new Vector2(1f, 0f), toCam, allowLower) ? ForegroundCutawaySillM : fullExtH;
            var hF = ShouldLowerExteriorWall(new Vector2(0f, -1f), toCam, allowLower) ? ForegroundCutawaySillM : fullExtH;
            var hB = ShouldLowerExteriorWall(new Vector2(0f, 1f), toCam, allowLower) ? ForegroundCutawaySillM : fullExtH;

            EmitWallRunWithCap(ref cursor, bRot, groundOrigin, -hw + wt * 0.5f, -hd, -hw + wt * 0.5f, hd, wt, hL, wallCol, trimCol, 0f);
            EmitWallRunWithCap(ref cursor, bRot, groundOrigin, hw - wt * 0.5f, -hd, hw - wt * 0.5f, hd, wt, hR, wallCol, trimCol, 0f);
            EmitWallRunWithCap(ref cursor, bRot, groundOrigin, -hw, -hd + wt * 0.5f, hw, -hd + wt * 0.5f, wt, hF, wallCol, trimCol, BuildingWallSegmentBuilder.ExteriorDoorwayWidthM);
            EmitWallRunWithCap(ref cursor, bRot, groundOrigin, -hw, hd - wt * 0.5f, hw, hd - wt * 0.5f, wt, hB, wallCol, trimCol, d >= 7.5f ? BuildingWallSegmentBuilder.ExteriorDoorwayWidthM : 0f);

            var intDoorW = GodotResidentialLayoutScaler.ResolveInteriorDoorwayWidth(_activeBuildingIsResidential);
            for (var i = 0; i < _activeInteriorWalls.Count; i++)
            {
                var ln = _activeInteriorWalls[i].Line;
                var lowerInt = ShouldLowerInteriorWall(ln.Ax, ln.Az, ln.Bx, ln.Bz, obsLoc, toCam, camDist, allowLower);
                var wallH = lowerInt ? ForegroundCutawaySillM : fullIntH;
                EmitWallRunWithCap(ref cursor, bRot, groundOrigin, ln.Ax, ln.Az, ln.Bx, ln.Bz, 0.16f, wallH, wallCol.Darkened(0.06f), trimCol, intDoorW);
            }
        }

        private void ApplyDirectionalKitCutawayMesh(
            BuildingCutCache cache, MeshInstance3D cut, Vector3 groundOrigin, float yawRad, float w, float d, float storeyH)
        {
            if (_forcedMaxFloor > 0 || cut == null || cut.IsQueuedForDeletion()) return;
            if (cache.SourceFullMesh == null || !GodotObject.IsInstanceValid(cache.SourceFullMesh))
            {
                if (cut.Mesh is ArrayMesh src && !_generatedDirectionalMeshIds.Contains(src.GetInstanceId()))
                    cache.SourceFullMesh = src;
                else
                    return;
            }

            var bRot = Basis.FromEuler(new Vector3(0f, yawRad, 0f));
            ResolveDirectionalCameraContext(bRot, groundOrigin, out var toCam, out var camDist, out var obsLoc, out var allowLower);
            float minX = _hasKitBounds ? _kitMinX : -w * 0.5f, maxX = _hasKitBounds ? _kitMaxX : w * 0.5f;
            float minZ = _hasKitBounds ? _kitMinZ : -d * 0.5f, maxZ = _hasKitBounds ? _kitMaxZ : d * 0.5f;
            var floorWorldY = groundOrigin.Y + _activeFloorDeckRelY;
            var fullTopY = floorWorldY + ResolveFullWallHeightM(storeyH);
            var sillWorldY = floorWorldY + ForegroundCutawaySillM;

            var built = BuildDirectionalCutawayArrayMesh(
                cache.SourceFullMesh, cut.GlobalTransform, groundOrigin, bRot.Inverse(),
                minX, maxX, minZ, maxZ, floorWorldY, sillWorldY, fullTopY, toCam, camDist, obsLoc, allowLower);
            if (built != null && built.GetSurfaceCount() > 0)
            {
                cut.Mesh = built;
                cut.SetInstanceShaderParameter("clip_y", fullTopY + 0.15f);
                _generatedDirectionalMeshIds.Add(built.GetInstanceId());
                cache.LoweredMesh = built;
                cache.LoweredXform = cut.GlobalTransform;
            }
        }

        private ArrayMesh BuildDirectionalCutawayArrayMesh(
            ArrayMesh srcMesh, Transform3D xf, Vector3 groundOrigin, Basis invRot,
            float minX, float maxX, float minZ, float maxZ,
            float floorWorldY, float sillWorldY, float fullTopY,
            Vector2 toCamLocalXZ, float camDistXZ, Vector2 obsLocalXZ, bool allowLowering)
        {
            var isId = xf == Transform3D.Identity;
            var invXf = isId ? Transform3D.Identity : xf.AffineInverse();
            var result = new ArrayMesh();
            for (var s = 0; s < srcMesh.GetSurfaceCount(); s++)
            {
                if (srcMesh.SurfaceGetPrimitiveType(s) != Mesh.PrimitiveType.Triangles) continue;
                var arr = srcMesh.SurfaceGetArrays(s);
                if (!BuildDirectionalSurface(arr, xf, invXf, isId, groundOrigin, invRot, minX, maxX, minZ, maxZ, floorWorldY, sillWorldY, fullTopY, toCamLocalXZ, camDistXZ, obsLocalXZ, allowLowering, out var outArr))
                    continue;
                result.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, outArr);
                var mat = srcMesh.SurfaceGetMaterial(s);
                if (mat != null) result.SurfaceSetMaterial(result.GetSurfaceCount() - 1, mat);
            }
            return result;
        }

        private bool BuildDirectionalSurface(
            Godot.Collections.Array arr, Transform3D xf, Transform3D invXf, bool isId,
            Vector3 groundOrigin, Basis invRot, float minX, float maxX, float minZ, float maxZ,
            float floorWorldY, float sillWorldY, float fullTopY,
            Vector2 toCam, float camDist, Vector2 obsLoc, bool allowLower,
            out Godot.Collections.Array outArr)
        {
            outArr = null;
            if (arr == null || arr.Count <= (int)Mesh.ArrayType.Vertex) return false;
            var verts = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            if (verts == null || verts.Length < 3) return false;
            var norms = arr.Count > (int)Mesh.ArrayType.Normal ? arr[(int)Mesh.ArrayType.Normal].AsVector3Array() : null;
            var uvs = arr.Count > (int)Mesh.ArrayType.TexUV ? arr[(int)Mesh.ArrayType.TexUV].AsVector2Array() : null;
            var cols = arr.Count > (int)Mesh.ArrayType.Color ? arr[(int)Mesh.ArrayType.Color].AsColorArray() : null;
            var idx = arr.Count > (int)Mesh.ArrayType.Index ? arr[(int)Mesh.ArrayType.Index].AsInt32Array() : null;
            var hasIdx = idx != null && idx.Length >= 3;
            var hasNorm = norms != null && norms.Length == verts.Length;
            var hasUv = uvs != null && uvs.Length == verts.Length;
            var hasCol = cols != null && cols.Length == verts.Length;
            var triCount = hasIdx ? idx.Length / 3 : verts.Length / 3;

            _cutVertsBuf.Clear(); _cutNormsBuf.Clear(); _cutUvsBuf.Clear(); _cutColsBuf.Clear();
            for (var t = 0; t < triCount; t++)
            {
                int i0 = hasIdx ? idx[t * 3] : t * 3, i1 = hasIdx ? idx[t * 3 + 1] : t * 3 + 1, i2 = hasIdx ? idx[t * 3 + 2] : t * 3 + 2;
                if ((uint)i0 >= (uint)verts.Length || (uint)i1 >= (uint)verts.Length || (uint)i2 >= (uint)verts.Length) continue;
                Vector3 w0 = isId ? verts[i0] : xf * verts[i0], w1 = isId ? verts[i1] : xf * verts[i1], w2 = isId ? verts[i2] : xf * verts[i2];
                var tMinY = MathF.Min(w0.Y, MathF.Min(w1.Y, w2.Y));
                var tMaxY = MathF.Max(w0.Y, MathF.Max(w1.Y, w2.Y));
                if (tMinY > fullTopY + 0.25f) continue;

                var lowerTri = tMaxY > sillWorldY + 0.05f && ShouldLowerKitTriangle(w0, w1, w2, groundOrigin, invRot, minX, maxX, minZ, maxZ, toCam, camDist, obsLoc, allowLower);
                if (lowerTri && tMinY >= sillWorldY + 0.08f) continue;

                var capY = lowerTri ? sillWorldY : fullTopY;
                if (w0.Y > capY) w0.Y = capY;
                if (w1.Y > capY) w1.Y = capY;
                if (w2.Y > capY) w2.Y = capY;

                _cutVertsBuf.Add(isId ? w0 : invXf * w0);
                _cutVertsBuf.Add(isId ? w1 : invXf * w1);
                _cutVertsBuf.Add(isId ? w2 : invXf * w2);
                if (hasNorm) { _cutNormsBuf.Add(norms[i0]); _cutNormsBuf.Add(norms[i1]); _cutNormsBuf.Add(norms[i2]); }
                if (hasUv) { _cutUvsBuf.Add(uvs[i0]); _cutUvsBuf.Add(uvs[i1]); _cutUvsBuf.Add(uvs[i2]); }
                if (hasCol) { _cutColsBuf.Add(cols[i0]); _cutColsBuf.Add(cols[i1]); _cutColsBuf.Add(cols[i2]); }
            }
            if (_cutVertsBuf.Count < 3) return false;
            outArr = new Godot.Collections.Array();
            outArr.Resize((int)Mesh.ArrayType.Max);
            outArr[(int)Mesh.ArrayType.Vertex] = _cutVertsBuf.ToArray();
            if (hasNorm) outArr[(int)Mesh.ArrayType.Normal] = _cutNormsBuf.ToArray();
            if (hasUv) outArr[(int)Mesh.ArrayType.TexUV] = _cutUvsBuf.ToArray();
            if (hasCol) outArr[(int)Mesh.ArrayType.Color] = _cutColsBuf.ToArray();
            return true;
        }

        private static bool ShouldLowerKitTriangle(
            Vector3 w0, Vector3 w1, Vector3 w2, Vector3 groundOrigin, Basis invRot,
            float minX, float maxX, float minZ, float maxZ,
            Vector2 toCam, float camDist, Vector2 obsLoc, bool allowLower)
        {
            if (!allowLower) return false;
            var l0 = invRot * (w0 - groundOrigin);
            var l1 = invRot * (w1 - groundOrigin);
            var l2 = invRot * (w2 - groundOrigin);
            var n = (l1 - l0).Cross(l2 - l0);
            var nLen2 = n.LengthSquared();
            if (nLen2 < 1e-8f) return false;
            var nNorm = n / MathF.Sqrt(nLen2);
            var cx = (l0.X + l1.X + l2.X) * (1f / 3f);
            var cz = (l0.Z + l1.Z + l2.Z) * (1f / 3f);
            var spanX = MathF.Max(l0.X, MathF.Max(l1.X, l2.X)) - MathF.Min(l0.X, MathF.Min(l1.X, l2.X));
            var spanZ = MathF.Max(l0.Z, MathF.Max(l1.Z, l2.Z)) - MathF.Min(l0.Z, MathF.Min(l1.Z, l2.Z));
            var isHorizontal = MathF.Abs(nNorm.Y) > 0.70f;
            var wallRunsAlongZ = isHorizontal ? (spanZ >= spanX) : (MathF.Abs(nNorm.X) > MathF.Abs(nNorm.Z) + 0.1f || spanZ > spanX + 0.12f);
            var wallRunsAlongX = isHorizontal ? (spanX >= spanZ) : (MathF.Abs(nNorm.Z) > MathF.Abs(nNorm.X) + 0.1f || spanX > spanZ + 0.12f);
            const float edgeTol = 0.44f;

            var nearL = cx <= minX + edgeTol; var nearR = cx >= maxX - edgeTol;
            var nearF = cz <= minZ + edgeTol; var nearB = cz >= maxZ - edgeTol;
            if ((nearL || nearR) && wallRunsAlongZ)
            {
                if (nearL && ShouldLowerExteriorWall(new Vector2(-1f, 0f), toCam, true)) return true;
                if (nearR && ShouldLowerExteriorWall(new Vector2(1f, 0f), toCam, true)) return true;
                if (!wallRunsAlongX) return false;
            }
            if ((nearF || nearB) && wallRunsAlongX)
            {
                if (nearF && ShouldLowerExteriorWall(new Vector2(0f, -1f), toCam, true)) return true;
                if (nearB && ShouldLowerExteriorWall(new Vector2(0f, 1f), toCam, true)) return true;
                return false;
            }

            // Interior wall triangle: lower ONLY if directly between camera and active observer!
            float vx = cx - obsLoc.X, vz = cz - obsLoc.Y;
            var fwd = vx * toCam.X + vz * toCam.Y;
            if (fwd < 0.18f || fwd > MathF.Min(MathF.Max(camDist, 4f), 26f)) return false;
            var lat = MathF.Abs(vx * -toCam.Y + vz * toCam.X);
            return lat <= 1.25f;
        }

        private bool VerifyDirectionalCutawaySelfTest()
        {
            var src = new ArrayMesh();
            // 2 walls: South wall at z = +4 (facing +Z), North wall at z = -4 (facing -Z), full height 3.05 m.
            var verts = new Vector3[]
            {
                new(-4f, 0f, 4f), new(4f, 0f, 4f), new(4f, 3.05f, 4f),
                new(-4f, 0f, -4f), new(4f, 0f, -4f), new(4f, 3.05f, -4f)
            };
            var arrays = new Godot.Collections.Array();
            arrays.Resize((int)Mesh.ArrayType.Max);
            arrays[(int)Mesh.ArrayType.Vertex] = verts;
            src.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);

            // Camera at South (+Z): South wall must drop to <= 0.60m, North back wall must stay >= 2.85m!
            var southCam = BuildDirectionalCutawayArrayMesh(src, Transform3D.Identity, Vector3.Zero, Basis.Identity, -4f, 4f, -4f, 4f, 0f, ForegroundCutawaySillM, 3.05f, new Vector2(0f, 1f), 12f, Vector2.Zero, true);
            var (southY1, northY1) = MeasureWallPeakY(southCam);
            var pass1 = southY1 <= ForegroundCutawaySillM + 0.05f && northY1 >= FullWallMinHeightM;

            // Orbit camera 180 deg to North (-Z): North wall drops to <= 0.60m, South wall rises to >= 2.85m!
            var northCam = BuildDirectionalCutawayArrayMesh(src, Transform3D.Identity, Vector3.Zero, Basis.Identity, -4f, 4f, -4f, 4f, 0f, ForegroundCutawaySillM, 3.05f, new Vector2(0f, -1f), 12f, Vector2.Zero, true);
            var (southY2, northY2) = MeasureWallPeakY(northCam);
            var pass2 = northY2 <= ForegroundCutawaySillM + 0.05f && southY2 >= FullWallMinHeightM;
            return pass1 && pass2;
        }

        private static (float SouthMaxY, float NorthMaxY) MeasureWallPeakY(ArrayMesh mesh)
        {
            float sMax = 0f, nMax = 0f;
            if (mesh == null || mesh.GetSurfaceCount() == 0) return (0f, 0f);
            var v = mesh.SurfaceGetArrays(0)[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            for (var i = 0; i < v.Length; i++)
            {
                if (v[i].Z > 0f && v[i].Y > sMax) sMax = v[i].Y;
                if (v[i].Z < 0f && v[i].Y > nMax) nMax = v[i].Y;
            }
            return (sMax, nMax);
        }
    }
}
