// GodotInteriorDresser.Doors.cs — R24-A2 interior doorway detection & architectural dressing:
// Extracts exact interior KitSlot_door panels from the live Cutaway mesh (with room-edge fallback),
// then emits contrasting pale cream door jambs & protruding header architraves, two-panel recessed
// door moldings, bright brushed-brass lever handles & escutcheons on both faces, oak/steel floor
// threshold strips, and 2 ajar swinging interior doors (all batched into _propMesh — 0 extra draws,
// inline .SrgbToLinear()).

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private const float FullArchitecturalDoorHeightM = 2.08f;
        private static readonly Color DoorCasingCream = new(0.86f, 0.83f, 0.76f);
        private static readonly Color DoorLeafOak = new(0.46f, 0.30f, 0.18f);
        private static readonly Color DoorPanelRecess = new(0.27f, 0.16f, 0.10f);
        private static readonly Color DoorBrassLever = new(0.92f, 0.77f, 0.34f);
        private static readonly Color DoorBrassPlate = new(0.76f, 0.62f, 0.26f);
        private static readonly Color DoorThresholdOak = new(0.58f, 0.42f, 0.26f);
        private static readonly Color DoorThresholdMetal = new(0.70f, 0.72f, 0.74f);
        private static readonly Color DoorOpenReveal = new(0.52f, 0.48f, 0.42f);

        private struct DetectedDoor
        {
            public float MinX, MaxX, MinZ, MaxZ, MinY, MaxY;
            public float CenterX => 0.5f * (MinX + MaxX);
            public float CenterZ => 0.5f * (MinZ + MaxZ);
            public float SpanX => MaxX - MinX;
            public float SpanZ => MaxZ - MinZ;
            public bool AlongX => SpanX >= SpanZ;
            public float Width => AlongX ? SpanX : SpanZ;
            public float Thickness => AlongX ? SpanZ : SpanX;
        }

        private readonly List<DetectedDoor> _detectedDoors = new(16);
        private readonly List<DetectedDoor> _cachedKitDoors = new(16);
        private ulong _cachedDoorScanCutId;

        private void EmitCutawayInteriorDoors(
            ref int pCount, Basis invRot, Basis bRot, Vector3 origin, float w, float d,
            IReadOnlyDictionary<string, InteriorRectXZ[]> rects, Vector2 centerXZ, MeshInstance3D knownCut = null)
        {
            _detectedDoors.Clear();
            var floorY = GetRoomFloorSurfaceY();
            var cut = knownCut ?? FindCutawayMeshNode(_interiorsRoot?.GetParent());
            if (cut != null && cut.Mesh != null)
            {
                var cutId = cut.GetInstanceId();
                if (cutId == _cachedDoorScanCutId) _detectedDoors.AddRange(_cachedKitDoors);
                else
                {
                    DetectKitInteriorDoors(cut, invRot, origin, w, d, floorY);
                    _cachedKitDoors.Clear();
                    _cachedKitDoors.AddRange(_detectedDoors);
                    _cachedDoorScanCutId = cutId;
                }
            }

            if (_detectedDoors.Count == 0 && rects != null && rects.Count > 1)
                DetectFallbackRoomBoundaryDoors(rects, centerXZ, w, d, floorY);

            if (_activeInteriorDoors.Count > 0)
            {
                for (var i = 0; i < _activeInteriorDoors.Count && pCount < MaxRenderedProps - 24; i++)
                {
                    var dRec = _activeInteriorDoors[i];
                    if (!IsDoorConnectedToAnyVisibleRoom(in dRec)) continue;
                    var lower = IsInteriorDoorWallLowered(in dRec, bRot, origin);
                    var det = BuildDetectedFromActiveDoor(in dRec, floorY);
                    EmitSingleArchitecturalDoor(ref pCount, bRot, origin, in det, floorY, dRec.IsOpen, (i & 1) == 0 ? 1f : -1f, lower);
                }
                return;
            }

            var ajarEmitted = 0;
            for (var i = 0; i < _detectedDoors.Count && pCount < MaxRenderedProps - 24; i++)
            {
                var door = _detectedDoors[i];
                var swingAjar = !_activeBuildingIsResidential && ajarEmitted < 2 && (i == 0 || i == 2 || (i == 1 && _detectedDoors.Count <= 2));
                EmitSingleArchitecturalDoor(ref pCount, bRot, origin, in door, floorY, swingAjar, (i & 1) == 0 ? 1f : -1f, lowerForCam: false);
                if (swingAjar) ajarEmitted++;
            }
        }

        private static DetectedDoor BuildDetectedFromActiveDoor(in CutawayInteriorDoor d, float floorY)
        {
            var hw = d.WidthM * 0.5f;
            return d.AlongX
                ? new DetectedDoor { MinX = d.LocalX - hw, MaxX = d.LocalX + hw, MinZ = d.LocalZ - 0.08f, MaxZ = d.LocalZ + 0.08f, MinY = floorY, MaxY = floorY + FullArchitecturalDoorHeightM }
                : new DetectedDoor { MinX = d.LocalX - 0.08f, MaxX = d.LocalX + 0.08f, MinZ = d.LocalZ - hw, MaxZ = d.LocalZ + hw, MinY = floorY, MaxY = floorY + FullArchitecturalDoorHeightM };
        }

        private void DetectKitInteriorDoors(
            MeshInstance3D cut, Basis invRot, Vector3 origin, float w, float d, float floorY)
        {
            var xf = cut.GlobalTransform;
            var isId = xf == Transform3D.Identity;
            var minIntX = _hasKitBounds ? _kitMinX + 0.44f : -(w * 0.5f - 0.44f);
            var maxIntX = _hasKitBounds ? _kitMaxX - 0.44f : (w * 0.5f - 0.44f);
            var minIntZ = _hasKitBounds ? _kitMinZ + 0.44f : -(d * 0.5f - 0.44f);
            var maxIntZ = _hasKitBounds ? _kitMaxZ - 0.44f : (d * 0.5f - 0.44f);
            var yLo = floorY - 0.30f;
            var yHi = floorY + 2.55f;

            for (var s = 0; s < cut.Mesh.GetSurfaceCount(); s++)
            {
                if (cut.Mesh is ArrayMesh am && am.SurfaceGetPrimitiveType(s) != Mesh.PrimitiveType.Triangles) continue;
                var arr = cut.Mesh.SurfaceGetArrays(s);
                if (arr == null || arr.Count <= (int)Mesh.ArrayType.Color) continue;
                var verts = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                var cols = arr[(int)Mesh.ArrayType.Color].AsColorArray();
                if (verts == null || cols == null || verts.Length < 3 || cols.Length != verts.Length) continue;
                var idx = arr.Count > (int)Mesh.ArrayType.Index ? arr[(int)Mesh.ArrayType.Index].AsInt32Array() : null;
                var hasIdx = idx != null && idx.Length >= 3;
                var triCount = hasIdx ? idx.Length / 3 : verts.Length / 3;

                for (var t = 0; t < triCount; t++)
                {
                    var i0 = hasIdx ? idx[t * 3] : t * 3;
                    var i1 = hasIdx ? idx[t * 3 + 1] : t * 3 + 1;
                    var i2 = hasIdx ? idx[t * 3 + 2] : t * 3 + 2;
                    if ((uint)i0 >= (uint)verts.Length || (uint)i1 >= (uint)verts.Length || (uint)i2 >= (uint)verts.Length) continue;
                    if (!IsKitDoorColor(cols[i0])) continue;

                    var a = invRot * ((isId ? verts[i0] : xf * verts[i0]) - origin);
                    var b = invRot * ((isId ? verts[i1] : xf * verts[i1]) - origin);
                    var c = invRot * ((isId ? verts[i2] : xf * verts[i2]) - origin);
                    var n = (b - a).Cross(c - a);
                    if (n.LengthSquared() < 1e-8f || MathF.Abs(n.Normalized().Y) > 0.38f) continue;

                    var tMinY = MathF.Min(a.Y, MathF.Min(b.Y, c.Y));
                    var tMaxY = MathF.Max(a.Y, MathF.Max(b.Y, c.Y));
                    if (tMaxY < yLo + 0.35f || tMinY > yHi) continue;

                    var cx = (a.X + b.X + c.X) * (1f / 3f);
                    var cz = (a.Z + b.Z + c.Z) * (1f / 3f);
                    if (cx < minIntX || cx > maxIntX || cz < minIntZ || cz > maxIntZ) continue;

                    MergeDoorTriangleBounds(a, b, c);
                }
            }

            PruneDetectedDoors();
        }

        private static bool IsKitDoorColor(Color c) =>
            c.A < 0.5f && c.R >= 0.06f && c.R <= 0.55f && c.R > c.G * 1.45f && c.G > c.B * 1.35f;

        private void MergeDoorTriangleBounds(Vector3 a, Vector3 b, Vector3 c)
        {
            var minX = MathF.Min(a.X, MathF.Min(b.X, c.X));
            var maxX = MathF.Max(a.X, MathF.Max(b.X, c.X));
            var minZ = MathF.Min(a.Z, MathF.Min(b.Z, c.Z));
            var maxZ = MathF.Max(a.Z, MathF.Max(b.Z, c.Z));
            var minY = MathF.Min(a.Y, MathF.Min(b.Y, c.Y));
            var maxY = MathF.Max(a.Y, MathF.Max(b.Y, c.Y));
            const float pad = 0.22f;

            for (var i = 0; i < _detectedDoors.Count; i++)
            {
                var d = _detectedDoors[i];
                if (maxX + pad < d.MinX || minX - pad > d.MaxX || maxZ + pad < d.MinZ || minZ - pad > d.MaxZ) continue;
                d.MinX = MathF.Min(d.MinX, minX); d.MaxX = MathF.Max(d.MaxX, maxX);
                d.MinZ = MathF.Min(d.MinZ, minZ); d.MaxZ = MathF.Max(d.MaxZ, maxZ);
                d.MinY = MathF.Min(d.MinY, minY); d.MaxY = MathF.Max(d.MaxY, maxY);
                _detectedDoors[i] = d;
                return;
            }
            if (_detectedDoors.Count < 16)
                _detectedDoors.Add(new DetectedDoor { MinX = minX, MaxX = maxX, MinZ = minZ, MaxZ = maxZ, MinY = minY, MaxY = maxY });
        }

        private void PruneDetectedDoors()
        {
            for (var i = _detectedDoors.Count - 1; i >= 0; i--)
            {
                var d = _detectedDoors[i];
                var valid = d.Width >= 0.55f && d.Width <= 2.35f && d.Thickness <= 0.48f && (d.MaxY - d.MinY) >= 1.15f
                    && (_kitFloorTris.Count == 0 || IsPointInKitFloor(d.CenterX, d.CenterZ));
                if (!valid) _detectedDoors.RemoveAt(i);
            }
        }

        private void DetectFallbackRoomBoundaryDoors(
            IReadOnlyDictionary<string, InteriorRectXZ[]> rects, Vector2 centerXZ, float w, float d, float floorY)
        {
            var list = new List<(float X0, float Z0, float X1, float Z1)>(12);
            foreach (var kv in rects)
            {
                if (IsUpperFloorRoom(kv.Key) || kv.Value.Length == 0) continue;
                var r = kv.Value[0];
                var lcx = r.CenterX - centerXZ.X; var lcz = -(r.CenterZ - centerXZ.Y);
                list.Add((lcx - r.Width * 0.5f, lcz - r.Depth * 0.5f, lcx + r.Width * 0.5f, lcz + r.Depth * 0.5f));
            }
            for (var i = 0; i < list.Count && _detectedDoors.Count < 6; i++)
            {
                for (var j = i + 1; j < list.Count && _detectedDoors.Count < 6; j++)
                {
                    var a = list[i]; var b = list[j];
                    if (MathF.Abs(a.Z1 - b.Z0) < 0.35f || MathF.Abs(b.Z1 - a.Z0) < 0.35f)
                    {
                        var ox0 = MathF.Max(a.X0, b.X0); var ox1 = MathF.Min(a.X1, b.X1);
                        if (ox1 - ox0 >= 1.4f)
                        {
                            var z = MathF.Abs(a.Z1 - b.Z0) < 0.35f ? 0.5f * (a.Z1 + b.Z0) : 0.5f * (b.Z1 + a.Z0);
                            var cx = 0.5f * (ox0 + ox1);
                            _detectedDoors.Add(new DetectedDoor { MinX = cx - 0.60f, MaxX = cx + 0.60f, MinZ = z - 0.08f, MaxZ = z + 0.08f, MinY = floorY, MaxY = floorY + 2.15f });
                        }
                    }
                    else if (MathF.Abs(a.X1 - b.X0) < 0.35f || MathF.Abs(b.X1 - a.X0) < 0.35f)
                    {
                        var oz0 = MathF.Max(a.Z0, b.Z0); var oz1 = MathF.Min(a.Z1, b.Z1);
                        if (oz1 - oz0 >= 1.4f)
                        {
                            var x = MathF.Abs(a.X1 - b.X0) < 0.35f ? 0.5f * (a.X1 + b.X0) : 0.5f * (b.X1 + a.X0);
                            var cz = 0.5f * (oz0 + oz1);
                            _detectedDoors.Add(new DetectedDoor { MinX = x - 0.08f, MaxX = x + 0.08f, MinZ = cz - 0.60f, MaxZ = cz + 0.60f, MinY = floorY, MaxY = floorY + 2.15f });
                        }
                    }
                }
            }
        }

        private void EmitSingleArchitecturalDoor(
            ref int pCount, Basis bRot, Vector3 origin, in DetectedDoor door, float floorY, bool swingAjar, float swingSide, bool lowerForCam)
        {
            var doorW = Math.Clamp(door.Width, 0.78f, 1.80f);
            var doorH = lowerForCam ? ForegroundCutawaySillM : FullArchitecturalDoorHeightM;
            var wallT = MathF.Max(0.14f, door.Thickness);
            var frameDepth = wallT + 0.095f;
            var doorYaw = door.AlongX ? 0f : Mathf.Pi * 0.5f;
            var doorBasis = bRot * Basis.FromEuler(new Vector3(0f, doorYaw, 0f));
            var baseWorld = origin + bRot * new Vector3(door.CenterX, floorY, door.CenterZ);

            // 1. Contrasting pale cream painted side door jambs (+ header architrave on full-height walls).
            const float jambW = 0.095f;
            EmitDoorBox(ref pCount, doorBasis, baseWorld, new Vector3(-(doorW * 0.5f + jambW * 0.36f), doorH * 0.5f, 0f), new Vector3(jambW, doorH, frameDepth), DoorCasingCream);
            EmitDoorBox(ref pCount, doorBasis, baseWorld, new Vector3(doorW * 0.5f + jambW * 0.36f, doorH * 0.5f, 0f), new Vector3(jambW, doorH, frameDepth), DoorCasingCream);
            if (!lowerForCam)
                EmitDoorBox(ref pCount, doorBasis, baseWorld, new Vector3(0f, doorH + 0.055f, 0f), new Vector3(doorW + jambW * 2.1f, 0.11f, frameDepth + 0.02f), DoorCasingCream);

            // 2. Grounded oak + brushed-steel floor threshold saddle strip across the doorway.
            EmitDoorBox(ref pCount, doorBasis, baseWorld, new Vector3(0f, 0.011f, 0f), new Vector3(doorW + 0.06f, 0.020f, wallT + 0.30f), DoorThresholdOak);
            EmitDoorBox(ref pCount, doorBasis, baseWorld, new Vector3(0f, 0.018f, 0f), new Vector3(doorW - 0.04f, 0.010f, 0.075f), DoorThresholdMetal);

            // 3. Full-height (or lowered foreground) oak door leaf, recessed panel molding & brass lever handles.
            var faceZ = wallT * 0.5f + 0.014f;
            var leafH = MathF.Max(0.45f, doorH - 0.02f);
            var panelW = MathF.Max(0.42f, doorW - 0.24f);
            var handleY = MathF.Min(0.95f, leafH * 0.52f);
            for (var s = -1; s <= 1; s += 2)
            {
                var fz = s * faceZ;
                if (swingAjar)
                {
                    EmitDoorBox(ref pCount, doorBasis, baseWorld, new Vector3(0f, leafH * 0.50f, fz), new Vector3(doorW - 0.08f, leafH, 0.020f), DoorOpenReveal);
                    continue;
                }
                EmitDoorBox(ref pCount, doorBasis, baseWorld, new Vector3(0f, leafH * 0.50f, fz), new Vector3(doorW - 0.06f, leafH, 0.018f), DoorLeafOak);
                EmitDoorBox(ref pCount, doorBasis, baseWorld, new Vector3(0f, leafH * 0.38f, fz + s * 0.010f), new Vector3(panelW, leafH * 0.52f, 0.012f), DoorPanelRecess);
                if (!lowerForCam) EmitDoorHandlePair(ref pCount, doorBasis, baseWorld, doorW * 0.36f, handleY, fz + s * 0.018f, s);
            }

            if (swingAjar) EmitAjarSwungDoorLeaf(ref pCount, doorBasis, baseWorld, doorW, leafH, wallT, swingSide, lowerForCam);
        }

        private void EmitAjarSwungDoorLeaf(
            ref int pCount, Basis doorBasis, Vector3 baseWorld, float doorW, float leafH, float wallT, float swingSide, bool lowerForCam)
        {
            var leafW = MathF.Min(0.94f, doorW - 0.06f);
            var hingeLocal = new Vector3(-doorW * 0.48f, 0f, swingSide * (wallT * 0.5f + 0.02f));
            var hingeWorld = baseWorld + doorBasis * hingeLocal;
            var swingBasis = doorBasis * Basis.FromEuler(new Vector3(0f, -swingSide * 1.536f, 0f)); // ~88 deg open: leaf flat to wall, passage clear
            EmitDoorBox(ref pCount, swingBasis, hingeWorld, new Vector3(leafW * 0.5f, leafH * 0.50f, 0f), new Vector3(leafW, leafH, 0.052f), DoorLeafOak);
            EmitDoorBox(ref pCount, swingBasis, hingeWorld, new Vector3(leafW * 0.5f, leafH * 0.38f, swingSide * 0.026f), new Vector3(leafW * 0.72f, leafH * 0.50f, 0.012f), DoorPanelRecess);
            if (!lowerForCam)
            {
                EmitDoorHandlePair(ref pCount, swingBasis, hingeWorld, leafW * 0.84f, 0.95f, swingSide * 0.036f, swingSide);
                EmitDoorHandlePair(ref pCount, swingBasis, hingeWorld, leafW * 0.84f, 0.95f, -swingSide * 0.036f, -swingSide);
            }
        }

        private void EmitDoorHandlePair(
            ref int pCount, Basis basis, Vector3 origin, float x, float y, float z, float outSign)
        {
            EmitDoorBox(ref pCount, basis, origin, new Vector3(x, y, z), new Vector3(0.056f, 0.22f, 0.020f), DoorBrassPlate);
            EmitDoorBox(ref pCount, basis, origin, new Vector3(x - 0.055f, y + 0.02f, z + outSign * 0.034f), new Vector3(0.145f, 0.036f, 0.042f), DoorBrassLever);
        }

        private void EmitDoorBox(ref int pCount, Basis basis, Vector3 origin, Vector3 localOffset, Vector3 size, Color col)
        {
            if (pCount >= MaxRenderedProps) return;
            _propMesh.SetInstanceTransform(pCount, new Transform3D(basis * Basis.FromScale(size), origin + basis * localOffset));
            _propMesh.SetInstanceColor(pCount, col.SrgbToLinear());
            pCount++;
        }
    }
}
