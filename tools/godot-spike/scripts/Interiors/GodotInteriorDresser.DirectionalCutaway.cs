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
        private const float KitDoorwayCarveHeightM = 2.18f;

        private readonly struct DoorCutoutAperture
        {
            public readonly float Along, Perp, HalfW, PerpTol;
            public readonly bool AlongX, ExteriorOnly;
            public DoorCutoutAperture(float along, float perp, float halfW, float perpTol, bool alongX, bool exteriorOnly)
            { Along = along; Perp = perp; HalfW = halfW; PerpTol = perpTol; AlongX = alongX; ExteriorOnly = exteriorOnly; }
        }

        private struct CutTriVert { public Vector3 W, L, N; public Vector2 Uv; public Color Col; }

        private readonly HashSet<ulong> _generatedDirectionalMeshIds = new();
        private readonly List<Vector3> _cutVertsBuf = new(2048);
        private readonly List<Vector3> _cutNormsBuf = new(2048);
        private readonly List<Vector2> _cutUvsBuf = new(2048);
        private readonly List<Color> _cutColsBuf = new(2048);
        private readonly List<DoorCutoutAperture> _doorCutoutsBuf = new(32);
        private readonly List<(CutTriVert A, CutTriVert B, CutTriVert C)> _carveTriSrc = new(16);
        private readonly List<(CutTriVert A, CutTriVert B, CutTriVert C)> _carveTriDst = new(16);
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
            if (_activeIsKitBuilding) return false;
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

        private void EmitSolidWallSpan(
            ref int cursor, Basis bRot, Vector3 origin, float mx, float mz, float spanLen, float thick,
            float baseRelY, float height, bool alongX, Color wallCol, Color trimCol)
        {
            float sx = alongX ? spanLen : thick, sz = alongX ? thick : spanLen;
            EmitSlab(ref cursor, bRot, origin, new Vector3(mx, FloorTopY + baseRelY + height * 0.5f, mz), new Vector3(sx, height, sz), wallCol);
            EmitSlab(ref cursor, bRot, origin, new Vector3(mx, FloorTopY + baseRelY + height + 0.03f, mz), new Vector3(sx + 0.02f, 0.06f, sz + 0.02f), trimCol);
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
            CollectActiveDoorwayCutouts(groundOrigin, invRot, minX, maxX, minZ, maxZ);
            var isId = xf == Transform3D.Identity;
            var invXf = isId ? Transform3D.Identity : xf.AffineInverse();
            var result = new ArrayMesh();
            for (var s = 0; s < srcMesh.GetSurfaceCount(); s++)
            {
                if (srcMesh.SurfaceGetPrimitiveType(s) != Mesh.PrimitiveType.Triangles) continue;
                var arr = srcMesh.SurfaceGetArrays(s);
                if (!BuildDirectionalSurface(arr, xf, invXf, isId, groundOrigin, invRot, minX, maxX, minZ, maxZ, floorWorldY, sillWorldY, fullTopY, toCamLocalXZ, allowLowering, out var outArr))
                    continue;
                result.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, outArr);
                var mat = srcMesh.SurfaceGetMaterial(s);
                if (mat != null) result.SurfaceSetMaterial(result.GetSurfaceCount() - 1, mat);
            }
            return result;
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
            if (ActiveCutawayBuildingIndex >= 0 && _host?.EnterableBuildings != null
                && _host.EnterableBuildings.TryGetActiveProxy(ActiveCutawayBuildingIndex, out var proxy) && proxy != null)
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

        private bool BuildDirectionalSurface(
            Godot.Collections.Array arr, Transform3D xf, Transform3D invXf, bool isId,
            Vector3 groundOrigin, Basis invRot, float minX, float maxX, float minZ, float maxZ,
            float floorWorldY, float sillWorldY, float fullTopY, Vector2 toCam, bool allowLower,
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

                var lowerTri = tMaxY > sillWorldY + 0.05f && ShouldLowerKitTriangle(w0, w1, w2, groundOrigin, invRot, minX, maxX, minZ, maxZ, toCam, allowLower);
                if (lowerTri && tMinY >= sillWorldY + 0.08f) continue;

                var capY = lowerTri ? sillWorldY : fullTopY;
                if (w0.Y > capY) w0.Y = capY;
                if (w1.Y > capY) w1.Y = capY;
                if (w2.Y > capY) w2.Y = capY;

                var v0 = new CutTriVert { W = w0, L = invRot * (w0 - groundOrigin), N = hasNorm ? norms[i0] : Vector3.Up, Uv = hasUv ? uvs[i0] : Vector2.Zero, Col = hasCol ? cols[i0] : Colors.White };
                var v1 = new CutTriVert { W = w1, L = invRot * (w1 - groundOrigin), N = hasNorm ? norms[i1] : Vector3.Up, Uv = hasUv ? uvs[i1] : Vector2.Zero, Col = hasCol ? cols[i1] : Colors.White };
                var v2 = new CutTriVert { W = w2, L = invRot * (w2 - groundOrigin), N = hasNorm ? norms[i2] : Vector3.Up, Uv = hasUv ? uvs[i2] : Vector2.Zero, Col = hasCol ? cols[i2] : Colors.White };
                EmitKitTriangleCarvedByDoors(in v0, in v1, in v2, minX, maxX, minZ, maxZ, floorWorldY, invXf, isId, hasNorm, hasUv, hasCol);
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

        private void EmitKitTriangleCarvedByDoors(
            in CutTriVert v0, in CutTriVert v1, in CutTriVert v2,
            float minX, float maxX, float minZ, float maxZ, float floorWorldY,
            Transform3D invXf, bool isId, bool hasNorm, bool hasUv, bool hasCol)
        {
            var doorTopY = floorWorldY + KitDoorwayCarveHeightM;
            var tMinY = MathF.Min(v0.W.Y, MathF.Min(v1.W.Y, v2.W.Y));
            var tMaxY = MathF.Max(v0.W.Y, MathF.Max(v1.W.Y, v2.W.Y));
            if (_doorCutoutsBuf.Count == 0 || tMaxY <= floorWorldY + 0.04f || tMinY >= doorTopY)
            {
                PushCutTriToOutput(in v0, in v1, in v2, invXf, isId, hasNorm, hasUv, hasCol);
                return;
            }
            var n = (v1.L - v0.L).Cross(v2.L - v0.L);
            var nLen2 = n.LengthSquared();
            if (nLen2 < 1e-8f || MathF.Abs(n.Y) >= 0.55f * MathF.Sqrt(nLen2))
            {
                PushCutTriToOutput(in v0, in v1, in v2, invXf, isId, hasNorm, hasUv, hasCol);
                return;
            }

            _carveTriSrc.Clear();
            _carveTriSrc.Add((v0, v1, v2));
            for (var d = 0; d < _doorCutoutsBuf.Count && _carveTriSrc.Count > 0; d++)
            {
                _carveTriDst.Clear();
                CarveTriListAgainstAperture(_carveTriSrc, _doorCutoutsBuf[d], minX, maxX, minZ, maxZ, doorTopY, _carveTriDst);
                _carveTriSrc.Clear();
                for (var k = 0; k < _carveTriDst.Count; k++) _carveTriSrc.Add(_carveTriDst[k]);
            }
            for (var i = 0; i < _carveTriSrc.Count; i++)
            {
                var tri = _carveTriSrc[i];
                PushCutTriToOutput(in tri.A, in tri.B, in tri.C, invXf, isId, hasNorm, hasUv, hasCol);
            }
        }

        private static void CarveTriListAgainstAperture(
            List<(CutTriVert A, CutTriVert B, CutTriVert C)> src, in DoorCutoutAperture ap,
            float minX, float maxX, float minZ, float maxZ,
            float doorTopY, List<(CutTriVert A, CutTriVert B, CutTriVert C)> dst)
        {
            var axisMode = ap.AlongX ? 0 : 1;
            float aMin = ap.Along - ap.HalfW, aMax = ap.Along + ap.HalfW;
            Span<CutTriVert> tri = stackalloc CutTriVert[3];
            Span<CutTriVert> bufA = stackalloc CutTriVert[8];
            Span<CutTriVert> bufB = stackalloc CutTriVert[8];
            for (var i = 0; i < src.Count; i++)
            {
                var t = src[i];
                float a0 = ap.AlongX ? t.A.L.X : t.A.L.Z, a1 = ap.AlongX ? t.B.L.X : t.B.L.Z, a2 = ap.AlongX ? t.C.L.X : t.C.L.Z;
                float p0 = ap.AlongX ? t.A.L.Z : t.A.L.X, p1 = ap.AlongX ? t.B.L.Z : t.B.L.X, p2 = ap.AlongX ? t.C.L.Z : t.C.L.X;
                float minA = MathF.Min(a0, MathF.Min(a1, a2)), maxA = MathF.Max(a0, MathF.Max(a1, a2));
                float minP = MathF.Min(p0, MathF.Min(p1, p2)), maxP = MathF.Max(p0, MathF.Max(p1, p2));
                float cPerp = (p0 + p1 + p2) * (1f / 3f);
                if (maxA <= aMin + 0.01f || minA >= aMax - 0.01f || MathF.Abs(cPerp - ap.Perp) >= ap.PerpTol || maxP - minP >= 0.50f)
                { dst.Add(t); continue; }
                if (ap.ExteriorOnly)
                {
                    var onEdge = ap.AlongX ? (cPerp <= minZ + 0.55f || cPerp >= maxZ - 0.55f) : (cPerp <= minX + 0.55f || cPerp >= maxX - 0.55f);
                    if (!onEdge) { dst.Add(t); continue; }
                }
                tri[0] = t.A; tri[1] = t.B; tri[2] = t.C;
                var nL = ClipPolyHalfPlane(tri, 3, bufA, axisMode, aMin, -1f);
                AppendClippedPolyTris(bufA, nL, dst);
                var nR = ClipPolyHalfPlane(tri, 3, bufA, axisMode, aMax, 1f);
                AppendClippedPolyTris(bufA, nR, dst);
                var nM = ClipPolyHalfPlane(tri, 3, bufA, axisMode, aMin, 1f);
                nM = nM >= 3 ? ClipPolyHalfPlane(bufA, nM, bufB, axisMode, aMax, -1f) : 0;
                nM = nM >= 3 ? ClipPolyHalfPlane(bufB, nM, bufA, 2, doorTopY, 1f) : 0;
                AppendClippedPolyTris(bufA, nM, dst);
            }
        }

        private static int ClipPolyHalfPlane(
            ReadOnlySpan<CutTriVert> src, int srcCount, Span<CutTriVert> dst,
            int axisMode, float threshold, float sign)
        {
            var dstCount = 0;
            for (var i = 0; i < srcCount; i++)
            {
                var a = src[i];
                var b = src[i + 1 < srcCount ? i + 1 : 0];
                var da = (EvalCutAxis(in a, axisMode) - threshold) * sign;
                var db = (EvalCutAxis(in b, axisMode) - threshold) * sign;
                var inA = da >= -1e-4f;
                var inB = db >= -1e-4f;
                if (inA && dstCount < dst.Length) dst[dstCount++] = a;
                if (inA != inB && dstCount < dst.Length)
                {
                    var denom = da - db;
                    var t = MathF.Abs(denom) > 1e-6f ? Math.Clamp(da / denom, 0f, 1f) : 0.5f;
                    dst[dstCount++] = LerpCutVert(in a, in b, t);
                }
            }
            return dstCount;
        }

        private static void AppendClippedPolyTris(
            ReadOnlySpan<CutTriVert> poly, int count, List<(CutTriVert A, CutTriVert B, CutTriVert C)> dst)
        {
            for (var k = 1; k + 1 < count; k++)
            {
                if ((poly[k].W - poly[0].W).Cross(poly[k + 1].W - poly[0].W).LengthSquared() < 1e-8f) continue;
                dst.Add((poly[0], poly[k], poly[k + 1]));
            }
        }

        private static float EvalCutAxis(in CutTriVert v, int axisMode) =>
            axisMode == 0 ? v.L.X : (axisMode == 1 ? v.L.Z : v.W.Y);

        private static CutTriVert LerpCutVert(in CutTriVert a, in CutTriVert b, float t) => new()
        { W = a.W.Lerp(b.W, t), L = a.L.Lerp(b.L, t), N = a.N.Lerp(b.N, t), Uv = a.Uv.Lerp(b.Uv, t), Col = a.Col.Lerp(b.Col, t) };

        private void PushCutTriToOutput(
            in CutTriVert v0, in CutTriVert v1, in CutTriVert v2, Transform3D invXf,
            bool isId, bool hasNorm, bool hasUv, bool hasCol)
        {
            _cutVertsBuf.Add(isId ? v0.W : invXf * v0.W);
            _cutVertsBuf.Add(isId ? v1.W : invXf * v1.W);
            _cutVertsBuf.Add(isId ? v2.W : invXf * v2.W);
            if (hasNorm) { _cutNormsBuf.Add(v0.N); _cutNormsBuf.Add(v1.N); _cutNormsBuf.Add(v2.N); }
            if (hasUv) { _cutUvsBuf.Add(v0.Uv); _cutUvsBuf.Add(v1.Uv); _cutUvsBuf.Add(v2.Uv); }
            if (hasCol) { _cutColsBuf.Add(v0.Col); _cutColsBuf.Add(v1.Col); _cutColsBuf.Add(v2.Col); }
        }

        private static bool ShouldLowerKitTriangle(
            Vector3 w0, Vector3 w1, Vector3 w2, Vector3 groundOrigin, Basis invRot,
            float minX, float maxX, float minZ, float maxZ, Vector2 toCam, bool allowLower)
        {
            if (!allowLower) return false;
            Vector3 l0 = invRot * (w0 - groundOrigin), l1 = invRot * (w1 - groundOrigin), l2 = invRot * (w2 - groundOrigin);
            var n = (l1 - l0).Cross(l2 - l0);
            var nLen2 = n.LengthSquared();
            if (nLen2 < 1e-8f) return false;
            var nNorm = n / MathF.Sqrt(nLen2);
            float cx = (l0.X + l1.X + l2.X) * (1f / 3f), cz = (l0.Z + l1.Z + l2.Z) * (1f / 3f);
            var spanX = MathF.Max(l0.X, MathF.Max(l1.X, l2.X)) - MathF.Min(l0.X, MathF.Min(l1.X, l2.X));
            var spanZ = MathF.Max(l0.Z, MathF.Max(l1.Z, l2.Z)) - MathF.Min(l0.Z, MathF.Min(l1.Z, l2.Z));
            var isHorizontal = MathF.Abs(nNorm.Y) > 0.70f;
            var wallRunsAlongZ = isHorizontal ? (spanZ >= spanX) : (MathF.Abs(nNorm.X) > MathF.Abs(nNorm.Z) + 0.1f || spanZ > spanX + 0.12f);
            var wallRunsAlongX = isHorizontal ? (spanX >= spanZ) : (MathF.Abs(nNorm.Z) > MathF.Abs(nNorm.X) + 0.1f || spanX > spanZ + 0.12f);
            const float edgeTol = 0.50f;
            bool nearL = cx <= minX + edgeTol, nearR = cx >= maxX - edgeTol, nearF = cz <= minZ + edgeTol, nearB = cz >= maxZ - edgeTol;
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
            }
            return false;
        }

        internal bool VerifyDirectionalCutawaySelfTest()
        {
            var savedIdx = ActiveCutawayBuildingIndex; var savedKit = _activeUsingKitDoors;
            var savedDoors = _activeInteriorDoors.Count > 0 ? new List<CutawayInteriorDoor>(_activeInteriorDoors) : null;
            try
            {
                ActiveCutawayBuildingIndex = -1; _activeUsingKitDoors = false; _activeInteriorDoors.Clear();
                var src = new ArrayMesh();
                // South wall (z=+4), North wall (z=-4), plus 2-segment continuous interior wall at z=+1.0 (center + side).
                var verts = new Vector3[]
                {
                    new(-4f, 0f, 4f), new(4f, 0f, 4f), new(4f, 3.05f, 4f),
                    new(-4f, 0f, -4f), new(4f, 0f, -4f), new(4f, 3.05f, -4f),
                    new(-0.8f, 0f, 1f), new(0.8f, 0f, 1f), new(0.8f, 3.05f, 1f),
                    new(1.6f, 0f, 1f), new(3.2f, 0f, 1f), new(3.2f, 3.05f, 1f)
                };
                var arrays = new Godot.Collections.Array(); arrays.Resize((int)Mesh.ArrayType.Max);
                arrays[(int)Mesh.ArrayType.Vertex] = verts;
                src.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);

                var southCam = BuildDirectionalCutawayArrayMesh(src, Transform3D.Identity, Vector3.Zero, Basis.Identity, -4f, 4f, -4f, 4f, 0f, ForegroundCutawaySillM, 3.05f, new Vector2(0f, 1f), 12f, Vector2.Zero, true);
                var (s1, n1, intC1, intS1) = MeasureWallPeakY(southCam);
                var pass1 = s1 <= ForegroundCutawaySillM + 0.05f && n1 >= FullWallMinHeightM && intC1 >= FullWallMinHeightM && intS1 >= FullWallMinHeightM;

                var northCam = BuildDirectionalCutawayArrayMesh(src, Transform3D.Identity, Vector3.Zero, Basis.Identity, -4f, 4f, -4f, 4f, 0f, ForegroundCutawaySillM, 3.05f, new Vector2(0f, -1f), 12f, Vector2.Zero, true);
                var (s2, n2, intC2, intS2) = MeasureWallPeakY(northCam);
                return pass1 && n2 <= ForegroundCutawaySillM + 0.05f && s2 >= FullWallMinHeightM && intC2 >= FullWallMinHeightM && intS2 >= FullWallMinHeightM;
            }
            finally
            {
                ActiveCutawayBuildingIndex = savedIdx; _activeUsingKitDoors = savedKit;
                _activeInteriorDoors.Clear(); if (savedDoors != null) _activeInteriorDoors.AddRange(savedDoors);
            }
        }

        private static (float SouthMaxY, float NorthMaxY, float IntCenterMaxY, float IntSideMaxY) MeasureWallPeakY(ArrayMesh mesh)
        {
            float sMax = 0f, nMax = 0f, icMax = 0f, isMax = 0f;
            if (mesh == null || mesh.GetSurfaceCount() == 0) return (0f, 0f, 0f, 0f);
            var v = mesh.SurfaceGetArrays(0)[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            for (var i = 0; i < v.Length; i++)
            {
                if (v[i].Z > 2.5f && v[i].Y > sMax) sMax = v[i].Y;
                else if (v[i].Z < -2.5f && v[i].Y > nMax) nMax = v[i].Y;
                else if (MathF.Abs(v[i].Z - 1f) < 0.25f)
                {
                    if (v[i].X < 1.2f && v[i].Y > icMax) icMax = v[i].Y;
                    if (v[i].X > 1.2f && v[i].Y > isMax) isMax = v[i].Y;
                }
            }
            return (sMax, nMax, icMax, isMax);
        }
    }
}
