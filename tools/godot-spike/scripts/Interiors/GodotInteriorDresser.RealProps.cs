// GodotInteriorDresser.RealProps.cs — Milestone G26: Batched real game-ready .glb prop emission
// for both canonical interior-prop-bindings.json placements and supplemental Floor-0 rooms
// (supermarket gondolas, coolers, checkout counter/POS, stockroom racks/crates, office desks,
// chairs, monitors, restrooms, bedrooms, living rooms, kitchens) with graceful BoxMesh fallback.

using System;
using System.Collections.Generic;
using Godot;

namespace Zombera.GodotSpike
{
    public sealed partial class GodotInteriorDresser
    {
        private static readonly string[] RetailShelfKeys =
            { "shop_shelf_grocery", "shop_shelf_assorted", "shop_shelf_bagged", "shop_shelf_beverages" };

        private readonly GodotInteriorPropLibrary _propLibrary = new();
        private readonly List<(Vector2 A, Vector2 B, Vector2 C, float Y, float Area)> _kitFloorRawTris = new(256);
        private readonly List<(Vector2 A, Vector2 B, Vector2 C)> _kitFloorTris = new(256);
        private const float KitPropWallInsetM = 0.28f;
        private static readonly Color RetailFrameSlate = new(0.29f, 0.314f, 0.345f); // #4A5058 mid-dark slate metal
        private static readonly Color RetailWarmTimber = new(0.46f, 0.33f, 0.21f);
        private static readonly Color RetailTexturedFrameTint = new(0.42f, 0.45f, 0.49f);
        private static readonly Color RetailTexturedShelfTint = new(0.56f, 0.52f, 0.47f);
        private int _placedFootprintCount, _realPropsMatched, _fallbackBoxProps, _lastHouseRetailPropsEmitted, _lastHouseTallGridPropsEmitted, _lastWallClipViolations;
        private ulong _cachedFloorScanCutId;
        private float _cachedFloorScanRelY;
        private readonly Dictionary<int, float> _floorYBuckets = new(16);

        public int RealPropsMatchedCount => _realPropsMatched;
        public int RealPropsGlbTypes => _propLibrary.LastFlushedGlbTypes;
        public int AvailableRealPropGlbs => _propLibrary.AvailableGlbCount;

        private void InitializeRealPropLibrary()
        {
            _orchLayouts.Initialize(_paths);
            _propLibrary.Initialize(_interiorsRoot, _paths?.InteriorPropsDir);
            RegisterAllWarmupPropIds();
        }

        private void ClearRealPropsVisible()
        {
            _propLibrary.ClearVisible();
            _movingDoors?.Show(0);
        }

        private void LogCatalogRealPropStatus()
        {
            var matchedDefs = _propLibrary.CountMatchedCatalogDefs(_loader?.Props);
            var totalDefs = _loader?.Props?.Count ?? 0;
            GD.Print($"[Interiors] RealPropsCatalog={matchedDefs}/{totalDefs} GlbAvailable={_propLibrary.AvailableGlbCount}");
            RunOrchLayoutSelfTest();
        }

        private void RecordPlacedFootprint(float lx, float lz)
        {
            if (_placedFootprintCount < _placedPropLocalXZ.Length)
                _placedPropLocalXZ[_placedFootprintCount++] = new Vector2(lx, lz);
        }

        private float ScanKitCutawayFloorGeometry(MeshInstance3D cut, Vector3 groundOrigin, float yawRad)
        {
            var cutId = cut.GetInstanceId();
            if (cutId == _cachedFloorScanCutId && _kitFloorTris.Count > 0) return _cachedFloorScanRelY;
            _kitFloorRawTris.Clear(); _floorYBuckets.Clear();
            float cdx = cut.GlobalPosition.X - groundOrigin.X, cdz = cut.GlobalPosition.Z - groundOrigin.Z;
            if (cdx * cdx + cdz * cdz > 144f) return FloorTopY + 0.135f;
            float cutBaseY = cut.GlobalPosition.Y, minY = cutBaseY - 0.10f, maxY = cutBaseY + 0.65f, bestFloorY = cutBaseY + 0.10f;
            var foundFloor = false; var xf = cut.GlobalTransform; var isId = xf == Transform3D.Identity;
            var invRot = Basis.FromEuler(new Vector3(0f, -yawRad, 0f));

            for (var s = 0; s < cut.Mesh.GetSurfaceCount(); s++)
            {
                if (cut.Mesh is ArrayMesh am && am.SurfaceGetPrimitiveType(s) != Mesh.PrimitiveType.Triangles) continue;
                var arr = cut.Mesh.SurfaceGetArrays(s);
                if (arr == null || arr.Count <= (int)Mesh.ArrayType.Vertex) continue;
                var verts = arr[(int)Mesh.ArrayType.Vertex].AsVector3Array();
                if (verts == null || verts.Length < 3) continue;
                var idx = arr.Count > (int)Mesh.ArrayType.Index ? arr[(int)Mesh.ArrayType.Index].AsInt32Array() : null;
                var hasIdx = idx != null && idx.Length >= 3; var triCount = hasIdx ? idx.Length / 3 : verts.Length / 3;
                for (var t = 0; t < triCount; t++)
                {
                    int i0 = hasIdx ? idx[t * 3] : t * 3, i1 = hasIdx ? idx[t * 3 + 1] : t * 3 + 1, i2 = hasIdx ? idx[t * 3 + 2] : t * 3 + 2;
                    if ((uint)i0 >= (uint)verts.Length || (uint)i1 >= (uint)verts.Length || (uint)i2 >= (uint)verts.Length) continue;
                    Vector3 a = isId ? verts[i0] : xf * verts[i0], b = isId ? verts[i1] : xf * verts[i1], c = isId ? verts[i2] : xf * verts[i2];
                    if (MathF.Abs(a.Y - b.Y) > 0.03f || MathF.Abs(a.Y - c.Y) > 0.03f || a.Y < minY || a.Y > maxY) continue;
                    var area2 = MathF.Abs((b.X - a.X) * (c.Z - a.Z) - (c.X - a.X) * (b.Z - a.Z));
                    if (area2 < 0.50f) continue;
                    Vector3 la = invRot * (a - groundOrigin), lb = invRot * (b - groundOrigin), lc = invRot * (c - groundOrigin);
                    var area = area2 * 0.5f;
                    _kitFloorRawTris.Add((new Vector2(la.X, la.Z), new Vector2(lb.X, lb.Z), new Vector2(lc.X, lc.Z), a.Y, area));
                    var bk = (int)MathF.Round(a.Y * 20f);
                    _floorYBuckets[bk] = _floorYBuckets.TryGetValue(bk, out var cur) ? cur + area : area;
                }
            }

            if (_floorYBuckets.Count > 0)
            {
                var bestArea = -1f;
                foreach (var kv in _floorYBuckets)
                {
                    float sum = kv.Value + (_floorYBuckets.TryGetValue(kv.Key - 1, out var lo) ? lo : 0f) + (_floorYBuckets.TryGetValue(kv.Key + 1, out var hi) ? hi : 0f);
                    if (sum > bestArea) { bestArea = sum; bestFloorY = kv.Key * 0.05f; foundFloor = true; }
                }
            }

            float kMinX = float.MaxValue, kMaxX = float.MinValue, kMinZ = float.MaxValue, kMaxZ = float.MinValue;
            for (var i = 0; i < _kitFloorRawTris.Count; i++)
            {
                var tri = _kitFloorRawTris[i];
                if (MathF.Abs(tri.Y - bestFloorY) > 0.08f) continue;
                _kitFloorTris.Add((tri.A, tri.B, tri.C));
                ExpandLocalXZ(new Vector3(tri.A.X, 0f, tri.A.Y), ref kMinX, ref kMaxX, ref kMinZ, ref kMaxZ);
                ExpandLocalXZ(new Vector3(tri.B.X, 0f, tri.B.Y), ref kMinX, ref kMaxX, ref kMinZ, ref kMaxZ);
                ExpandLocalXZ(new Vector3(tri.C.X, 0f, tri.C.Y), ref kMinX, ref kMaxX, ref kMinZ, ref kMaxZ);
            }
            if (foundFloor && kMaxX - kMinX >= 3.5f && kMaxZ - kMinZ >= 3.5f && kMinX < 2.5f && kMaxX > -2.5f && kMinZ < 2.5f && kMaxZ > -2.5f)
            { _kitMinX = kMinX; _kitMaxX = kMaxX; _kitMinZ = kMinZ; _kitMaxZ = kMaxZ; _hasKitBounds = true; }
            else _kitFloorTris.Clear();
            _cachedFloorScanCutId = _kitFloorTris.Count > 0 ? cutId : 0UL;
            _cachedFloorScanRelY = bestFloorY - groundOrigin.Y;
            return _cachedFloorScanRelY;
        }

        private void GetInteriorPropBounds(float maxX, float maxZ, float wallInsetM, out float minX, out float maxXb, out float minZ, out float maxZb)
        {
            if (_hasKitBounds && _kitMaxX - _kitMinX > wallInsetM * 2.5f && _kitMaxZ - _kitMinZ > wallInsetM * 2.5f)
            { minX = _kitMinX + wallInsetM; maxXb = _kitMaxX - wallInsetM; minZ = _kitMinZ + wallInsetM; maxZb = _kitMaxZ - wallInsetM; return; }
            var pad = _activeBuildingIsResidential ? MathF.Max(0f, wallInsetM - 0.36f) : 0f;
            minX = -maxX + pad; maxXb = maxX - pad; minZ = -maxZ + pad; maxZb = maxZ - pad;
        }

        private static void ComputeRotatedHalfExtents(Basis localBasis, Vector3 size, out float extX, out float extZ)
        {
            var hx = size.X * 0.5f; var hz = size.Z * 0.5f;
            extX = MathF.Abs(localBasis.X.X) * hx + MathF.Abs(localBasis.Z.X) * hz;
            extZ = MathF.Abs(localBasis.X.Z) * hx + MathF.Abs(localBasis.Z.Z) * hz;
        }

        private bool TryFitPropInsideFloor(
            ref float x, ref float z, float extX, float extZ, float targetX, float targetZ,
            float bMinX, float bMaxX, float bMinZ, float bMaxZ, float maxOutsideRejectM)
        {
            var loX = bMinX + extX; var hiX = bMaxX - extX;
            var loZ = bMinZ + extZ; var hiZ = bMaxZ - extZ;
            if (loX > hiX || loZ > hiZ) return false;
            if (x < loX - maxOutsideRejectM || x > hiX + maxOutsideRejectM || z < loZ - maxOutsideRejectM || z > hiZ + maxOutsideRejectM) return false;

            x = Math.Clamp(x, loX, hiX);
            z = Math.Clamp(z, loZ, hiZ);
            if (_kitFloorTris.Count == 0) return true;
            if (IsFootprintInsideKitFloor(x, z, extX, extZ)) return true;

            var dx = targetX - x; var dz = targetZ - z;
            var dist = MathF.Sqrt(dx * dx + dz * dz);
            if (dist < 0.05f) return false;
            var nx = dx / dist; var nz = dz / dist;
            for (var step = 1; step <= 8; step++)
            {
                var cx = Math.Clamp(x + nx * (step * 0.24f), loX, hiX);
                var cz = Math.Clamp(z + nz * (step * 0.24f), loZ, hiZ);
                if (!IsFootprintInsideKitFloor(cx, cz, extX, extZ)) continue;
                x = cx; z = cz;
                return true;
            }
            return false;
        }

        private bool IsFootprintInsideKitFloor(float cx, float cz, float extX, float extZ)
        {
            var wallPad = _authoredKitId.Length > 0 ? 0.10f : _activeBuildingIsResidential ? 0.30f : 0.03f;
            var px = extX + wallPad; var pz = extZ + wallPad;
            return IsPointInKitFloor(cx, cz)
                && IsPointInKitFloor(cx - px, cz - pz) && IsPointInKitFloor(cx + px, cz - pz)
                && IsPointInKitFloor(cx - px, cz + pz) && IsPointInKitFloor(cx + px, cz + pz);
        }

        private bool TryClipRectToKitFloor(ref float x0, ref float x1, ref float z0, ref float z1, float origW, float origD)
        {
            if (_kitFloorTris.Count == 0) return true;
            var pad = _activeBuildingIsResidential ? 0.28f : 0.08f;
            const float step = 0.12f;
            var minW = origW >= 0.35f ? 0.16f : 0.022f;
            var minD = origD >= 0.35f ? 0.16f : 0.022f;

            for (var iter = 0; iter < 48; iter++)
            {
                if (x1 - x0 < minW || z1 - z0 < minD) return false;
                var mx = 0.5f * (x0 + x1); var mz = 0.5f * (z0 + z1);
                var bl = IsPointInKitFloor(x0 - pad, z0 - pad);
                var br = IsPointInKitFloor(x1 + pad, z0 - pad);
                var tl = IsPointInKitFloor(x0 - pad, z1 + pad);
                var tr = IsPointInKitFloor(x1 + pad, z1 + pad);
                var ml = IsPointInKitFloor(x0 - pad, mz);
                var mr = IsPointInKitFloor(x1 + pad, mz);
                var mb = IsPointInKitFloor(mx, z0 - pad);
                var mt = IsPointInKitFloor(mx, z1 + pad);
                if (bl && br && tl && tr && ml && mr && mb && mt && IsPointInKitFloor(mx, mz)) return true;

                var cL = (bl ? 0 : 1) + (ml ? 0 : 1) + (tl ? 0 : 1);
                var cR = (br ? 0 : 1) + (mr ? 0 : 1) + (tr ? 0 : 1);
                var cB = (bl ? 0 : 1) + (mb ? 0 : 1) + (br ? 0 : 1);
                var cT = (tl ? 0 : 1) + (mt ? 0 : 1) + (tr ? 0 : 1);
                var maxBad = Math.Max(Math.Max(cL, cR), Math.Max(cB, cT));
                if (maxBad == 0) return false;
                if (cL == maxBad) x0 += step;
                if (cR == maxBad) x1 -= step;
                if (cB == maxBad) z0 += step;
                if (cT == maxBad) z1 -= step;
            }
            return false;
        }

        private bool IsPointInKitFloor(float px, float pz)
        {
            for (var i = 0; i < _kitFloorTris.Count; i++)
            {
                var t = _kitFloorTris[i];
                var d1 = (px - t.B.X) * (t.A.Y - t.B.Y) - (t.A.X - t.B.X) * (pz - t.B.Y);
                var d2 = (px - t.C.X) * (t.B.Y - t.C.Y) - (t.B.X - t.C.X) * (pz - t.C.Y);
                var d3 = (px - t.A.X) * (t.C.Y - t.A.Y) - (t.C.X - t.A.X) * (pz - t.A.Y);
                if (!((d1 < -1e-3f || d2 < -1e-3f || d3 < -1e-3f) && (d1 > 1e-3f || d2 > 1e-3f || d3 > 1e-3f))) return true;
            }
            return false;
        }

        private static bool IsTallGridBookcaseId(string propKeyOrId)
        {
            if (string.IsNullOrWhiteSpace(propKeyOrId) || propKeyOrId == "home-play-shelf") return false;
            var n = propKeyOrId.ToLowerInvariant();
            // Any tall dark multi-cubby grid shelf variant — residential swaps these for the low warm oak bookcase.
            return n.Contains("bookcase") || n.Contains("tallopenbookcase") || n.Contains("gridshelf")
                || n.Contains("shelfgrid") || n.Contains("cubby") || n.Contains("cubeshelf")
                || n.Contains("openshelf") || n.Contains("etagere")
                || n.Contains("shelf") || n.Contains("shelv") || n.Contains("racking") || n.Contains("racks-") || n.StartsWith("rack_", StringComparison.Ordinal);
        }

        private int UploadActiveRealAndFallbackProps(
            Vector3 groundOrigin, Basis invRot, Basis bRot, float w, float d, float maxX, float maxZ,
            IReadOnlyDictionary<string, InteriorRectXZ[]> rects, Vector2 centerXZ, string archetype, MeshInstance3D knownCut = null)
        {
            _placedFootprintCount = 0; _occupiedBoxes.Clear(); _realPropsMatched = 0; _fallbackBoxProps = 0;
            _lastHouseRetailPropsEmitted = 0; _lastHouseTallGridPropsEmitted = 0; _lastWallClipViolations = 0;
            _activeBuildingIsResidential = IsResidentialBuilding(archetype, ResolveActiveBuildingUse(), ReferenceEquals(rects, _kitRoomRects) ? _authoredKitId : "");
            BuildWalkwayAndDoorClearanceZones(groundOrigin, invRot, w, d);
            _propLibrary.BeginBatch();
            PlaceEssentialFixtures(bRot, groundOrigin, maxX, maxZ);

            var pCount = 0;
            var isShop = !_activeBuildingIsResidential && IsRetailArchetype(archetype);
            var floorBaseWorldY = groundOrigin.Y + GetPropFloorBaseY();
            GetInteriorPropBounds(maxX, maxZ, ResolvePropWallInsetM(), out var bMinX, out var bMaxX, out var bMinZ, out var bMaxZ);
            float midX = (bMinX + bMaxX) * 0.5f, midZ = (bMinZ + bMaxZ) * 0.5f;

            for (var i = 0; i < _activeProps.Count && pCount < MaxRenderedProps - 8; i++)
            {
                var p = _activeProps[i];
                if (p.FloorLevel > _forcedMaxFloor) continue;
                var isRetailFixture = IsRetailShelfOrFixtureId(p.PropKey) || IsRetailShelfOrFixtureId(p.PropId);
                if (_activeBuildingIsResidential && isRetailFixture) continue;
                var isTallGrid = _activeBuildingIsResidential && (IsTallGridBookcaseId(p.PropKey) || IsTallGridBookcaseId(p.PropId));
                // House #78 left wall: drop tall dark open-cubby bookcases in homes; warm dwarf-wall furniture already dresses the wall.
                if (isTallGrid) continue;
                var local = invRot * (p.WorldPosition - groundOrigin);
                var maxH = _activeBuildingIsResidential ? (p.Role == "shelf" ? 0.86f : 1.04f) : (p.Role == "shelf" ? 1.56f : 1.85f);
                var targetSize = new Vector3(p.EffectiveSize.X, MathF.Min(p.EffectiveSize.Y, maxH), p.EffectiveSize.Z);
                var propBasis = _activeBuildingIsResidential ? SnapBasisOrthogonal(bRot, p.WorldBasis) : p.WorldBasis;
                var yawOffDeg = _activeBuildingIsResidential ? MathF.Round(p.PropYawOffsetDeg / 90f) * 90f : p.PropYawOffsetDeg;
                var localBasis = MathF.Abs(yawOffDeg) > 0.01f
                    ? invRot * propBasis * Basis.FromEuler(new Vector3(0f, Mathf.DegToRad(yawOffDeg), 0f))
                    : invRot * propBasis;
                ComputeRotatedHalfExtents(localBasis, targetSize, out var extX, out var extZ);
                float lx = local.X, lz = local.Z;
                if (!TryFitPropInsideFloor(ref lx, ref lz, extX, extZ, midX, midZ, bMinX, bMaxX, bMinZ, bMaxZ, 0.75f)) continue;
                var relAboveFloor = MathF.Max(0f, p.LocalPosition.Y - 0.12f);
                if (_activeBuildingIsResidential && relAboveFloor > 0.72f) relAboveFloor = 0.72f;
                if (relAboveFloor < 0.35f && IsInHallwayRoom(lx, lz)) continue;
                if (relAboveFloor < 0.35f && ViolatesDoorOrWalkway(lx, lz, extX, extZ))
                {
                    var rIdx = FindRoomContainingLocalXZ(lx, lz, 0.25f);
                    if (rIdx < 0 || !TrySnapWallFurnitureToSolidWall(_activeRooms[rIdx].CenterX, _activeRooms[rIdx].CenterZ, _activeRooms[rIdx].Width, _activeRooms[rIdx].Depth, targetSize.X, targetSize.Z, bMinX, bMaxX, bMinZ, bMaxZ, 0, out lx, out lz, out var snapYaw, out extX, out extZ))
                        continue;
                    propBasis = bRot * Basis.FromEuler(new Vector3(0f, Mathf.DegToRad(snapYaw), 0f));
                }
                if (relAboveFloor < 0.35f && OverlapsAnyOccupied(lx, lz, extX, extZ, 0.14f)) continue;
                if (lx - extX < bMinX - 0.02f || lx + extX > bMaxX + 0.02f || lz - extZ < bMinZ - 0.02f || lz + extZ > bMaxZ + 0.02f) _lastWallClipViolations++;
                var propId = !isShop && isRetailFixture ? (_loader?.ResolvePropId("bookcase") ?? "bookcase") : p.PropId;
                if (_activeBuildingIsResidential && IsRetailShelfOrFixtureId(propId)) continue;
                if (!IsLocalPointInVisibleRoom(lx, lz))
                {
                    RecordPlacedFootprint(lx, lz);
                    if (relAboveFloor < 0.35f) RecordOccupiedBox(lx, lz, extX, extZ);
                    continue;
                }
                var clampedLocal = new Vector3(lx, local.Y, lz);
                var worldPos = new Vector3(groundOrigin.X, floorBaseWorldY + relAboveFloor, groundOrigin.Z) + bRot * new Vector3(lx, 0f, lz);

                if (!isTallGrid && _propLibrary.TryEnqueueProp(propId, worldPos, propBasis, targetSize, yawOffDeg))
                {
                    if (_activeBuildingIsResidential && IsTallGridBookcaseId(propId)) _lastHouseTallGridPropsEmitted++;
                    RecordPlacedFootprint(lx, lz);
                    if (relAboveFloor < 0.35f) RecordOccupiedBox(lx, lz, extX, extZ);
                    if (isShop)
                    {
                        var keyLower = $"{p.PropKey} {p.Role}".ToLowerInvariant();
                        if (!GodotInteriorPropLibrary.IsCrafted(propId) && (keyLower.Contains("shelf") || keyLower.Contains("gondola"))) EmitRealShelfStockDressings(ref pCount, propBasis, worldPos, targetSize, clampedLocal, _shelfCategorySeq++);
                        else if (keyLower.Contains("counter") || keyLower.Contains("checkout")) EmitCheckoutPosDetailOverlay(ref pCount, propBasis, worldPos, targetSize, clampedLocal);
                    }
                    _realPropsMatched++; continue;
                }

                EmitDetailedCanonicalProp(ref pCount, p, worldPos, clampedLocal, isShop);
                RecordPlacedFootprint(lx, lz);
                if (relAboveFloor < 0.35f) RecordOccupiedBox(lx, lz, extX, extZ);
                _fallbackBoxProps++;
            }

            EmitSupplementalRoomFurnishing(ref pCount, bRot, groundOrigin, w, d, maxX, maxZ, rects, centerXZ, archetype);
            if (_placedFootprintCount == 0 && _kitFloorTris.Count > 0 && !ReferenceEquals(rects, _kitRoomRects))
            {
                _kitFloorTris.Clear();
                EmitSupplementalRoomFurnishing(ref pCount, bRot, groundOrigin, w, d, maxX, maxZ, rects, centerXZ, archetype);
            }
            EmitCutawayInteriorDoors(ref pCount, invRot, bRot, groundOrigin, w, d, rects, centerXZ, knownCut);
            _propLibrary.FlushBatches(out var totalReal, out var glbTypes, allowPropShadows: !_activeBuildingIsResidential);
            if (_propMeshNode != null) _propMeshNode.CastShadow = _activeBuildingIsResidential ? GeometryInstance3D.ShadowCastingSetting.Off : GeometryInstance3D.ShadowCastingSetting.On;
            LiftNearBlackRealFurnitureMaterials();
            EnsureRetailDisplayFixtureContrast();
            _realPropsMatched = totalReal;
            _propMesh.VisibleInstanceCount = pCount;

            GD.Print($"[Interiors] RealProps={totalReal}/{totalReal + _fallbackBoxProps} GlbTypes={glbTypes} FallbackBox={_fallbackBoxProps}");
            return _placedFootprintCount;
        }

        private static Basis SnapBasisOrthogonal(Basis bRot, Basis worldBasis)
        {
            var rel = bRot.Inverse() * worldBasis;
            var yaw = MathF.Atan2(rel.Z.X, rel.Z.Z);
            var snapped = MathF.Round(yaw / (MathF.PI * 0.5f)) * (MathF.PI * 0.5f);
            return bRot * Basis.FromEuler(new Vector3(0f, snapped, 0f));
        }

        private bool TryEmitRealPropInRoom(
            string propKey, Basis bRot, Vector3 origin, float lx, float baseY, float lz,
            float localYawDeg, Vector3 maxSize, float rCx, float rCz, float rw, float rd, float maxX, float maxZ,
            bool allowCenterCorridor = false, bool exactPosition = false)
        {
            if (_propLibrary.AvailableGlbCount == 0 || _loader == null) return false;
            var def = _loader.TryGetPropDef(propKey);
            var propId = def != null ? def.PropId : propKey;
            if (_activeBuildingIsResidential && (IsRetailShelfOrFixtureId(propKey) || IsRetailShelfOrFixtureId(propId) || IsTallGridBookcaseId(propKey) || IsTallGridBookcaseId(propId))) return false;
            if (!_propLibrary.HasPropGlb(propId)) return false;

            var capH = _activeBuildingIsResidential && _authoredKitId.Length == 0 ? MathF.Min(maxSize.Y, 1.04f) : maxSize.Y;
            var tgt = def != null ? new Vector3(MathF.Min(maxSize.X, def.EffectiveSize.X), MathF.Min(capH, def.EffectiveSize.Y), MathF.Min(maxSize.Z, def.EffectiveSize.Z)) : new Vector3(maxSize.X, capH, maxSize.Z);
            var yawOff = _activeBuildingIsResidential ? MathF.Round((def?.YawOffsetDeg ?? 0f) / 90f) * 90f : (def?.YawOffsetDeg ?? 0f);
            var cleanLocalYaw = _activeBuildingIsResidential ? MathF.Round(localYawDeg / 90f) * 90f : localYawDeg;
            ComputeRotatedHalfExtents(Basis.FromEuler(new Vector3(0f, Mathf.DegToRad(cleanLocalYaw + yawOff), 0f)), tgt, out var extX, out var extZ);
            GetInteriorPropBounds(maxX, maxZ, ResolvePropWallInsetM(), out var bMinX, out var bMaxX, out var bMinZ, out var bMaxZ);
            float rMinX = MathF.Max(rCx - rw * 0.5f + 0.14f, bMinX), rMaxX = MathF.Min(rCx + rw * 0.5f - 0.14f, bMaxX);
            float rMinZ = MathF.Max(rCz - rd * 0.5f + 0.14f, bMinZ), rMaxZ = MathF.Min(rCz + rd * 0.5f - 0.14f, bMaxZ);
            float x = lx, z = lz;
            if (!TryFitPropInsideFloor(ref x, ref z, extX, extZ, rCx, rCz, rMinX, rMaxX, rMinZ, rMaxZ, 0.55f)) return false;
            if (exactPosition && (MathF.Abs(x - lx) > 0.01f || MathF.Abs(z - lz) > 0.01f)) return false;
            var checksFootprint = baseY < 0.30f || propKey == "washbasin";
            if (checksFootprint && (ViolatesDoorOrWalkway(x, z, extX, extZ, allowCenterCorridor) || OverlapsAnyOccupied(x, z, extX, extZ, 0.16f))) return false;
            if (x - extX < bMinX - 0.02f || x + extX > bMaxX + 0.02f || z - extZ < bMinZ - 0.02f || z + extZ > bMaxZ + 0.02f) _lastWallClipViolations++;

            if (!ReserveFixtureApproach(propKey, x, z, cleanLocalYaw + yawOff, tgt, rMinX, rMaxX, rMinZ, rMaxZ)) return false;
            RecordPlacedFootprint(x, z);
            if (checksFootprint) RecordOccupiedBox(x, z, extX, extZ);
            if (!IsLocalPointInVisibleRoom(x, z)) return true;

            var worldPos = origin + bRot * new Vector3(x, GetPropFloorBaseY() + baseY, z);
            var basis = MathF.Abs(cleanLocalYaw) > 0.01f ? bRot * Basis.FromEuler(new Vector3(0f, Mathf.DegToRad(cleanLocalYaw), 0f)) : bRot;
            var roomVariant = GodotInteriorPropLibrary.HasFabricVariants(propId)
                ? FindRoomContainingLocalXZ(rCx, rCz) + Math.Max(ActiveCutawayBuildingIndex, 0) : -1;
            return _propLibrary.TryEnqueueProp(propId, worldPos, basis, tgt, yawOff, roomVariant);
        }

        private bool TryFurnishRetailHallReal(
            ref int pCount, int canonicalCount, Basis bRot, Vector3 origin,
            float cx, float cz, float rw, float rd, float maxX, float maxZ)
        {
            if (_propLibrary.AvailableGlbCount == 0) return false;
            if (TradeDisplay != null)
                return FurnishSpecialtySalesRoom(bRot, origin, cx, cz, rw, rd, maxX, maxZ);
            var leftX = cx - rw * 0.27f; var rightX = cx + rw * 0.27f;
            var shelfW = MathF.Min(2.05f, rw * 0.34f);
            var rowZ1 = cz - rd * 0.20f; var rowZ2 = cz + rd * 0.04f;
            var placed = 0;

            var slots = new[]
            {
                (leftX, rowZ1, 0), (leftX, rowZ2, 1), (rightX, rowZ1, 2), (rightX, rowZ2, 3)
            };
            for (var i = 0; i < slots.Length; i++)
            {
                var yaw = (i & 1) == 0 ? 0f : 180f;
                var sz = new Vector3(shelfW, 1.54f, 0.58f);
                if (!HasPropNear(canonicalCount, slots[i].Item1, slots[i].Item2, 1.15f)
                    && TryEmitRealPropInRoom(RetailShelfKeys[slots[i].Item3], bRot, origin,
                        slots[i].Item1, 0f, slots[i].Item2, yaw, sz, cx, cz, rw, rd, maxX, maxZ))
                {
                    var placedLocal = _placedFootprintCount > 0 ? _placedPropLocalXZ[_placedFootprintCount - 1] : new Vector2(slots[i].Item1, slots[i].Item2);
                    var wPos = origin + bRot * new Vector3(placedLocal.X, GetPropFloorBaseY(), placedLocal.Y);
                    var b = yaw > 1f ? bRot * Basis.FromEuler(new Vector3(0f, Mathf.Pi, 0f)) : bRot;
                    if (!GodotInteriorPropLibrary.IsCrafted(_loader.ResolvePropId(RetailShelfKeys[slots[i].Item3]))) EmitRealShelfStockDressings(ref pCount, b, wPos, sz, new Vector3(placedLocal.X, 0f, placedLocal.Y), _shelfCategorySeq++);
                    placed++;
                }
            }

            var backZ = cz - rd * 0.42f;
            if (!HasPropNear(canonicalCount, leftX, backZ, 0.95f)
                && TryEmitRealPropInRoom("shop_multideck_cooler", bRot, origin, leftX, 0f, backZ, 0f,
                    new Vector3(MathF.Min(1.70f, rw * 0.30f), 1.64f, 0.72f), cx, cz, rw, rd, maxX, maxZ))
                placed++;
            if (!HasPropNear(canonicalCount, rightX, backZ, 0.95f)
                && TryEmitRealPropInRoom("shop_single_cooler", bRot, origin, rightX, 0f, backZ, 0f,
                    new Vector3(0.80f, 1.64f, 0.62f), cx, cz, rw, rd, maxX, maxZ))
                placed++;

            var frontZ = cz + rd * 0.32f;
            if (!HasPropNear(canonicalCount, leftX, frontZ, 1.10f)
                && TryEmitRealPropInRoom("shop_drinks_stand", bRot, origin, leftX, 0f, frontZ, 180f,
                    new Vector3(1.18f, 1.48f, 0.54f), cx, cz, rw, rd, maxX, maxZ))
                placed++;

            var counterSz = new Vector3(MathF.Min(1.85f, rw * 0.34f), 1.04f, 0.80f);
            if (!_kitRoomRoles.ContainsValue("Checkout") && !HasPropNear(canonicalCount, rightX, frontZ, 1.25f)
                && TryEmitRealPropInRoom("shop_counter", bRot, origin, rightX, 0f, frontZ, 180f,
                    counterSz, cx, cz, rw, rd, maxX, maxZ))
            {
                placed++;
                var cLocal = _placedFootprintCount > 0 ? _placedPropLocalXZ[_placedFootprintCount - 1] : new Vector2(rightX, frontZ);
                var cPos = origin + bRot * new Vector3(cLocal.X, GetPropFloorBaseY(), cLocal.Y);
                EmitCheckoutPosDetailOverlay(ref pCount, bRot * Basis.FromEuler(new Vector3(0f, Mathf.Pi, 0f)), cPos, counterSz, new Vector3(cLocal.X, 0f, cLocal.Y));
                TryEmitRealPropInRoom("cash_register", bRot, origin, rightX - 0.28f, 0.94f, frontZ, 180f,
                    new Vector3(0.68f, 0.42f, 0.52f), cx, cz, rw, rd, maxX, maxZ);
                TryEmitRealPropInRoom("pos_terminal", bRot, origin, rightX + 0.32f, 0.94f, frontZ, 180f,
                    new Vector3(0.42f, 0.52f, 0.36f), cx, cz, rw, rd, maxX, maxZ);
            }

            var endcapX = cx; var endcapZ = cz + rd * 0.16f;
            if (!HasPropNear(_placedFootprintCount, endcapX, endcapZ, 0.95f))
                TryEmitRealPropInRoom("storage_boxes", bRot, origin, endcapX, 0f, endcapZ, 0f, new Vector3(0.92f, 0.74f, 0.72f), cx, cz, rw, rd, maxX, maxZ);
            return placed > 0;
        }

        private bool TryFurnishZoneReal(
            Basis bRot, Vector3 origin, float cx, float cz, float rw, float rd,
            float maxX, float maxZ, RoomFunction fn, bool isShop)
        {
            if (_propLibrary.AvailableGlbCount == 0) return false;
            GetInteriorPropBounds(maxX, maxZ, ResolvePropWallInsetM(), out var bMinX, out var bMaxX, out var bMinZ, out var bMaxZ);
            var ok = false;
            switch (fn)
            {
                case RoomFunction.Storage:
                    ok |= TryEmitWallSnappedRealProp(isShop ? "shop_shelf_bagged" : "nightstand", bRot, origin, 0f, isShop ? new Vector3(MathF.Min(1.45f, rw * 0.52f), 1.50f, 0.48f) : new Vector3(0.68f, 0.62f, 0.50f), cx, cz, rw, rd, maxX, maxZ, 0, out _, out _, out _);
                    ok |= TryEmitWallSnappedRealProp("storage_boxes", bRot, origin, 0f, new Vector3(0.90f, 0.72f, 0.70f), cx, cz, rw, rd, maxX, maxZ, 2, out _, out _, out _);
                    return ok;
                case RoomFunction.Restroom:
                    ok |= TryEmitWallSnappedRealProp("washbasin", bRot, origin, 0.42f, new Vector3(0.66f, 0.34f, 0.46f), cx, cz, rw, rd, maxX, maxZ, 0, out _, out _, out _);
                    ok |= TryEmitWallSnappedRealProp("toilet", bRot, origin, 0f, new Vector3(0.42f, 0.78f, 0.62f), cx, cz, rw, rd, maxX, maxZ, 3, out _, out _, out _);
                    return ok;
                case RoomFunction.Study:
                    if (TryEmitWallSnappedRealProp("office_desk", bRot, origin, 0f, new Vector3(MathF.Min(1.48f, rw * 0.54f), 0.80f, 0.72f), cx, cz, rw, rd, maxX, maxZ, 0, out var dx, out var dz, out var dyaw))
                    {
                        ok = true;
                        TryEmitRealPropInRoom("monitor", bRot, origin, dx, 0.76f, dz, dyaw, new Vector3(0.54f, 0.42f, 0.26f), cx, cz, rw, rd, maxX, maxZ, allowCenterCorridor: true);
                        var rad = Mathf.DegToRad(dyaw);
                        TryEmitRealPropInRoom("office_chair", bRot, origin, dx + MathF.Sin(rad) * 0.68f, 0f, dz + MathF.Cos(rad) * 0.68f, dyaw + 180f, new Vector3(0.58f, 0.94f, 0.58f), cx, cz, rw, rd, maxX, maxZ);
                    }
                    if (!_activeBuildingIsResidential) TryEmitWallSnappedRealProp("bookcase", bRot, origin, 0f, new Vector3(1.05f, 1.50f, 0.42f), cx, cz, rw, rd, maxX, maxZ, 2, out _, out _, out _);
                    return ok;
                case RoomFunction.BedroomA:
                case RoomFunction.BedroomB:
                    ok |= TryEmitWallSnappedRealProp("bed_double", bRot, origin, 0f, new Vector3(MathF.Min(1.55f, rw * 0.50f), 0.95f, MathF.Min(1.98f, rd * 0.62f)), cx, cz, rw, rd, maxX, maxZ, 0, out _, out _, out _);
                    TryEmitWallSnappedRealProp("nightstand", bRot, origin, 0f, new Vector3(0.54f, 0.58f, 0.48f), cx, cz, rw, rd, maxX, maxZ, 3, out _, out _, out _);
                    return ok;
                case RoomFunction.Kitchen:
                    ok |= TryEmitWallSnappedRealProp("kitchen_counter", bRot, origin, 0f, new Vector3(MathF.Min(2.00f, rw * 0.58f), 0.94f, 0.62f), cx, cz, rw, rd, maxX, maxZ, 0, out _, out _, out _);
                    if (TryPlaceCenterRoomItem(cx, cz, rw, rd, MathF.Min(1.42f, rw * 0.44f), 0.86f, bMinX, bMaxX, bMinZ, bMaxZ, out var tw, out var td))
                        ok |= TryEmitRealPropInRoom("dining_table", bRot, origin, cx, 0f, cz, 0f, new Vector3(tw, 0.80f, td), cx, cz, rw, rd, maxX, maxZ, allowCenterCorridor: true);
                    return ok;
                default:
                    ok |= TryEmitWallSnappedRealProp("sofa_3seat", bRot, origin, 0f, new Vector3(MathF.Min(2.05f, rw * 0.60f), 0.88f, 0.86f), cx, cz, rw, rd, maxX, maxZ, 0, out _, out _, out _);
                    if (TryPlaceCenterRoomItem(cx, cz, rw, rd, MathF.Min(1.12f, rw * 0.38f), 0.62f, bMinX, bMaxX, bMinZ, bMaxZ, out var cw, out var cd))
                        ok |= TryEmitRealPropInRoom("coffee_table", bRot, origin, cx, 0f, cz, 0f, new Vector3(cw, 0.46f, cd), cx, cz, rw, rd, maxX, maxZ, allowCenterCorridor: true);
                    return ok;
            }
        }
    }
}
